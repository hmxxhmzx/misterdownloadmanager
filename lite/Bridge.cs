// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

static class Bridge {
    const string Origin = "chrome-extension://cdajkidmfgppfndphaiihnfpbkpbpmca/";
    const string Host = "org.mdm.lite";
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Registration = @"Software\Google\Chrome\NativeMessagingHosts\" + Host;
    public static readonly string Pipe = "MDMLite-" + WindowsIdentity.GetCurrent().User.Value;
    static readonly string Manifest = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "MDMLite", "host.json");

    public static void Register(bool enable) {
        using (var key = Registry.CurrentUser.CreateSubKey(Run)) {
            if (!enable) {
                key.DeleteValue("MDMLite", false);
                Registry.CurrentUser.DeleteSubKey(Registration, false);
                File.Delete(Manifest);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Manifest));
            var info = new { name = Host, description = "MDM Lite", path = Application.ExecutablePath,
                             type = "stdio", allowed_origins = new[] { Origin } };
            File.WriteAllText(Manifest, new JavaScriptSerializer().Serialize(info), new UTF8Encoding(false));
            using (var sub = Registry.CurrentUser.CreateSubKey(Registration)) sub.SetValue("", Manifest);
            key.SetValue("MDMLite", "\"" + Application.ExecutablePath + "\" --tray");
        }
    }

    public sealed class Item { public string url { get; set; } public string name { get; set; } }

    public static bool Native(string[] args) {
        if (args.Length == 0 || args[0] != Origin) return false;
        bool ok = false;
        try {
            var input = new BinaryReader(Console.OpenStandardInput());
            int size = input.ReadInt32();
            if (size <= 0 || size > 32768) throw new InvalidDataException();
            var bytes = input.ReadBytes(size);
            if (bytes.Length != size) throw new EndOfStreamException();
            var item = new JavaScriptSerializer().Deserialize<Item>(Encoding.UTF8.GetString(bytes));
            if (Transfer.Valid(item.url)) ok = Send(item.url, item.name ?? "");
        } catch (Exception) { }
        var output = new BinaryWriter(Console.OpenStandardOutput());
        var reply = Encoding.UTF8.GetBytes(ok ? "{\"ok\":true}" : "{\"ok\":false}");
        output.Write(reply.Length);
        output.Write(reply);
        output.Flush();
        return true;
    }

    public static bool Send(string url, string name) {
        using (var pipe = new NamedPipeClientStream(".", Pipe, PipeDirection.InOut,
                   PipeOptions.None, TokenImpersonationLevel.Identification)) {
            pipe.Connect(1500);
            var writer = new BinaryWriter(pipe);
            writer.Write(url);
            writer.Write(name);
            writer.Flush();
            return pipe.ReadByte() == 1;
        }
    }

    public static void Listen(Form main, Action<string,string> receive) {
        var user = WindowsIdentity.GetCurrent().User;
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl,
            System.Security.AccessControl.AccessControlType.Allow));
        while (true) {
            try {
                using (var pipe = new NamedPipeServerStream(Pipe, PipeDirection.InOut, 1,
                           PipeTransmissionMode.Byte, PipeOptions.None, 4096, 4096, acl)) {
                    pipe.WaitForConnection();
                    var reader = new BinaryReader(pipe);
                    string url = reader.ReadString(), name = reader.ReadString();
                    if (url != "" && !Transfer.Valid(url)) continue;
                    main.BeginInvoke(receive, url, name);
                    pipe.WriteByte(1);
                    pipe.Flush();
                }
            } catch (IOException) { Thread.Sleep(50); }
              catch (InvalidOperationException) { return; }
        }
    }
}
