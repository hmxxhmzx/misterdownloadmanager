// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

static class Bridge {
    const string Origin = "chrome-extension://cdajkidmfgppfndphaiihnfpbkpbpmca/";
    const string Host = "org.mdm.lite";
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Registration = @"Software\Google\Chrome\NativeMessagingHosts\" + Host;
    public static string Pipe { get { return "MDMLite2-" + WindowsIdentity.GetCurrent().User.Value; } }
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

    static NamedPipeClientStream Connect() {
        var pipe = new NamedPipeClientStream(".", Pipe, PipeDirection.InOut,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        try {
            pipe.Connect(2000);
            return pipe;
        } catch {
            pipe.Dispose();
            throw;
        }
    }

    public static void ShowList() {
        using (var pipe = Connect()) new ChromeJob(pipe, pipe).Reply("show");
    }

    public static bool Native(string[] args) {
        if (args.Length == 0 || args[0] != Origin) return false;
        try {
            using (var pipe = Connect()) {
                Relay(pipe);
            }
        } catch (IOException) {}
          catch (ObjectDisposedException) {}
          catch (TimeoutException) {}
          catch (UnauthorizedAccessException) {}
        return true;
    }

    public static void Relay(NamedPipeClientStream pipe) {
        // Chrome launches one short-lived host per port. Preserve native
        // message framing in both directions through the tray process.
        var forward = new Thread(() => {
            try {
                var source = Console.OpenStandardInput();
                var buffer = new byte[65536];
                int n;
                while ((n = source.Read(buffer, 0, buffer.Length)) > 0)
                    pipe.Write(buffer, 0, n);
            } catch (IOException) {}
              catch (ObjectDisposedException) {}
            finally { pipe.Dispose(); }
        }) { IsBackground = true };
        forward.Start();
        var output = Console.OpenStandardOutput();
        pipe.CopyTo(output);
        output.Flush();
    }

    static void Handle(NamedPipeServerStream pipe, Form main, Func<ChromeJob,Task> receive) {
        using (pipe) {
            var chrome = new ChromeJob(pipe, pipe);
            try {
                var job = chrome.Offered() ? chrome : null;
                var task = (Task)main.Invoke(receive, new object[] {job});
                task.GetAwaiter().GetResult();
            } catch (Exception) {
                // Disconnect releases the original download. Never log private paths.
            }
        }
    }

    public static void Listen(Form main, Func<ChromeJob,Task> receive) {
        var user = WindowsIdentity.GetCurrent().User;
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl,
            System.Security.AccessControl.AccessControlType.Allow));
        while (true) {
            NamedPipeServerStream pipe = null;
            try {
                pipe = new NamedPipeServerStream(Pipe, PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous, 65536, 65536, acl);
                pipe.WaitForConnection();
                new Thread(() => Handle(pipe, main, receive)) { IsBackground = true }.Start();
            } catch (IOException) {
                if (pipe != null) pipe.Dispose();
                Thread.Sleep(100);
            }
        }
    }
}
