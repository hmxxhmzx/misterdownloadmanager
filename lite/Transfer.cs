// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

sealed class Transfer {
    public long Done, Total = -1;

    public static void MarkInternet(string path) {
        if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
        // Framework 4.8 rejects ":" in File.WriteAllText paths. Use the Win32
        // file API for the alternate data stream on volumes which support it.
        string root = Path.GetPathRoot(path);
        if (root.StartsWith(@"\\") || new DriveInfo(root).DriveFormat != "NTFS") return;
        using (var handle = CreateFile(path + ":Zone.Identifier", 0x40000000, 0,
                    IntPtr.Zero, 2, 0, IntPtr.Zero))
        using (var stream = new FileStream(handle, FileAccess.Write))
        using (var writer = new StreamWriter(stream)) {
            writer.Write("[ZoneTransfer]\r\nZoneId=3\r\n");
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string path, uint access,
        uint share, IntPtr security, uint mode, uint flags, IntPtr template);

    public static bool Valid(string link) {
        Uri uri;
        return Uri.TryCreate(link, UriKind.Absolute, out uri)
            && (uri.Scheme == "https" || uri.Scheme == "http") && uri.UserInfo.Length == 0;
    }

    static bool Matches(HttpResponseMessage response, long start, long end, long size) {
        var range = response.Content.Headers.ContentRange;
        return (int)response.StatusCode == 206 && range != null && range.Unit == "bytes"
            && range.From == start && range.To == end && range.Length == size
            && response.Content.Headers.ContentEncoding.Count == 0;
    }

    async Task Copy(HttpResponseMessage response, string temp, long start, long length, CancellationToken token) {
        using (var input = await response.Content.ReadAsStreamAsync())
        using (token.Register(input.Dispose))
        using (var file = new FileStream(temp, FileMode.Open, FileAccess.Write, FileShare.Write, 65536, true)) {
            file.Position = start;
            byte[] buffer = new byte[65536];
            long count = 0;
            int n;
            while ((n = await input.ReadAsync(buffer, 0, buffer.Length, token)) != 0) {
                count += n;
                if (length >= 0 && count > length) throw new InvalidDataException();
                await file.WriteAsync(buffer, 0, n, token);
                Interlocked.Add(ref Done, n);
            }
            if (length >= 0 && count != length) throw new EndOfStreamException();
        }
    }

    async Task Part(HttpClient client, Uri url, string temp, long start, long end,
                    EntityTagHeaderValue tag, CancellationToken token) {
        using (var request = new HttpRequestMessage(HttpMethod.Get, url)) {
            request.Headers.Range = new RangeHeaderValue(start, end);
            request.Headers.IfRange = new RangeConditionHeaderValue(tag);
            using (var r = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)) {
                if (!Matches(r, start, end, Total) || !tag.Equals(r.Headers.ETag))
                    throw new InvalidDataException();
                await Copy(r, temp, start, end - start + 1, token);
            }
        }
    }

    async Task Fetch(HttpClient client, string url, string temp, CancellationToken token) {
        using (var probe = new HttpRequestMessage(HttpMethod.Get, url)) {
            probe.Headers.Range = new RangeHeaderValue(0, 0);
            using (var r = await client.SendAsync(probe, HttpCompletionOption.ResponseHeadersRead, token)) {
                if ((int)r.StatusCode == 200) {
                    await Whole(r, temp, token);
                    return;
                }
                var range = r.Content.Headers.ContentRange;
                var tag = r.Headers.ETag;
                // Never join fragments without a strong validator for the same representation.
                if (range != null && range.Length >= 1048576 && tag != null && !tag.IsWeak
                    && Matches(r, 0, 0, range.Length.Value)) {
                    Total = range.Length.Value;
                    var parts = new Task[8];
                    long step = Total / parts.Length;
                    for (int i = 0; i < parts.Length; i++)
                        parts[i] = Part(client, r.RequestMessage.RequestUri, temp, i * step,
                            i == parts.Length - 1 ? Total - 1 : (i + 1) * step - 1, tag, token);
                    try {
                        await Task.WhenAll(parts);
                        return;
                    } catch (InvalidDataException) {
                        token.ThrowIfCancellationRequested();
                        using (File.Create(temp)) {}
                        Interlocked.Exchange(ref Done, 0);
                    }
                }
            }
        }
        using (var r = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token))
            await Whole(r, temp, token);
    }

    async Task Whole(HttpResponseMessage r, string temp, CancellationToken token) {
        if ((int)r.StatusCode != 200 || r.Content.Headers.ContentEncoding.Count != 0)
            throw new HttpRequestException("HTTP " + (int)r.StatusCode);
        Total = r.Content.Headers.ContentLength ?? -1;
        await Copy(r, temp, 0, Total, token);
    }

    public async Task Run(string url, string path, CancellationToken token) {
        if (!Valid(url)) throw new ArgumentException();
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".part";
        using (new FileStream(temp, FileMode.CreateNew, FileAccess.Write)) {}
        try {
            using (var client = new HttpClient(new HttpClientHandler { UseCookies = false })) {
                await Fetch(client, url, temp, token);
            }
            token.ThrowIfCancellationRequested();
            MarkInternet(temp);
            File.Move(temp, path);
        } finally {
            File.Delete(temp);
        }
    }
}
