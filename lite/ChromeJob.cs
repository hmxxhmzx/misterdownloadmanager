// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

// A single Chrome download. Browser requests, including their credentials,
// never pass through this process. The browser can supply bytes, not a destination.
sealed class ChromeJob {
    const int Parts = 8;
    readonly BinaryReader input;
    readonly BinaryWriter output;
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    readonly string stage = "MDM-" + Guid.NewGuid().ToString("N");
    readonly long[] positions = new long[Parts];
    public string Host { get; private set; }
    public string Name { get; private set; }

    sealed class Message {
        public string op { get; set; }
        public string host { get; set; }
        public string name { get; set; }
        public string path { get; set; }
        public long size { get; set; }
        public long received { get; set; }
    }

    public ChromeJob(Stream from, Stream to) {
        input = new BinaryReader(from);
        output = new BinaryWriter(to);
    }

    byte[] Read() {
        int size = input.ReadInt32();
        if (size <= 0 || size > 300000) throw new InvalidDataException();
        var data = input.ReadBytes(size);
        if (data.Length != size) throw new EndOfStreamException();
        return data;
    }

    Message Parse(byte[] data) {
        if (data.Length > 32768) throw new InvalidDataException();
        var m = json.Deserialize<Message>(Encoding.UTF8.GetString(data));
        if (m == null) throw new InvalidDataException();
        return m;
    }

    public void Reply(string op, int index = -1) {
        var bytes = Encoding.UTF8.GetBytes(json.Serialize(new { op, stage, index }));
        lock (output) {
            output.Write(bytes.Length);
            output.Write(bytes);
            output.Flush();
        }
    }

    public bool Offered() {
        var request = Parse(Read());
        if (request.op == "show") return false;
        if (request.op != "offer" || String.IsNullOrEmpty(request.name)) throw new InvalidDataException();
        Host = request.host ?? "";
        Name = request.name;
        Reply("hello");
        if (Parse(Read()).op != "choose") throw new InvalidDataException();
        return true;
    }

    void WriteBlock(byte[] data, FileStream file, Transfer job) {
        // Large messages use [index,"base64"] with a single digit index.
        // Decode directly instead of building a JSON object graph per block.
        int n = data.Length;
        if (n < 10 || data[2] != ',' || data[3] != '"' || data[n-2] != '"' || data[n-1] != ']')
            throw new InvalidDataException();
        int i = data[1] - '0';
        if (i < 0 || i >= Parts) throw new InvalidDataException();
        var bytes = Convert.FromBase64String(Encoding.ASCII.GetString(data, 4, n - 6));
        long end = i == Parts - 1 ? job.Total : (job.Total / Parts) * (i + 1);
        if (bytes.Length == 0 || bytes.Length > end - positions[i]) throw new InvalidDataException();
        file.Position = positions[i];
        file.Write(bytes, 0, bytes.Length);
        positions[i] += bytes.Length;
        Interlocked.Add(ref job.Done, bytes.Length);
        Reply("ack", i);
    }

    void MoveOriginal(Message m, string path, Transfer job) {
        // Only move a completed Chrome file from this job's unpredictable folder.
        // Respect a different path explicitly chosen in Chrome. Never replace files.
        if (String.IsNullOrEmpty(m.path) || !Path.IsPathRooted(m.path) ||
            m.path.StartsWith(@"\\") || m.path.IndexOf(':', 2) >= 0)
            throw new InvalidDataException();
        var file = new FileInfo(m.path);
        if (file.Directory.Name != stage || !file.Exists ||
            (file.Directory.Attributes & FileAttributes.ReparsePoint) != 0 ||
            (file.Attributes & FileAttributes.ReparsePoint) != 0 ||
            (m.size >= 0 && file.Length != m.size)) throw new InvalidDataException();
        long length = file.Length;
        string folder = file.DirectoryName;
        File.Move(file.FullName, path);
        Interlocked.Exchange(ref job.Done, length);
        try { Directory.Delete(folder, false); }
        catch (IOException) {}
        catch (UnauthorizedAccessException) {}
    }

    public void Run(string path, Transfer job, CancellationToken token) {
        string temp = null;
        FileStream file = null;
        try {
            Reply("save");
            while (true) {
                var data = Read();
                token.ThrowIfCancellationRequested();
                if (data[0] == '[' && file != null) {
                    WriteBlock(data, file, job);
                    continue;
                }
                var m = Parse(data);
                if (m.op == "split" && temp == null && m.size >= 1048576) {
                    string part = Path.Combine(Path.GetDirectoryName(path), stage + ".part");
                    file = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    temp = part;
                    job.Total = m.size;
                    for (int i = 0; i < Parts; i++) positions[i] = i * (m.size / Parts);
                } else if (m.op == "finish" && file != null && job.Done == job.Total) {
                    file.Dispose();
                    // Mark files assembled outside Chrome as Internet downloads on NTFS.
                    Transfer.MarkInternet(temp);
                    File.Move(temp, path);
                    temp = null;
                    return;
                } else if (m.op == "progress" || m.op == "original") {
                    if (file != null) {
                        file.Dispose();
                        file = null;
                        File.Delete(temp);
                        temp = null;
                    }
                    if (m.op == "original") {
                        MoveOriginal(m, path, job);
                        return;
                    }
                    Interlocked.Exchange(ref job.Done, m.received);
                    Interlocked.Exchange(ref job.Total, m.size);
                } else {
                    throw new InvalidDataException();
                }
            }
        } finally {
            if (file != null) file.Dispose();
            if (temp != null) File.Delete(temp);
        }
    }
}
