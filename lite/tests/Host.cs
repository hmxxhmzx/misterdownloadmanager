// Run the native messaging relay and tray-side receiver over a disposable
// named pipe. Replace the Windows save dialog with the test's private folder.
using System;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
class Host {
    static void Main() {
        string pipe = "mdm-test-" + Guid.NewGuid().ToString("N");
        using (var server = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1,
                       PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
        using (var client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous)) {
            var relay = Task.Run(() => {
                client.Connect(2000);
                Bridge.Relay(client);
            });
            server.WaitForConnection();
            var job = new ChromeJob(server, server);
            if (!job.Offered()) throw new InvalidDataException();
            var path = Path.Combine(Environment.GetEnvironmentVariable("HOME"), Path.GetFileName(job.Name));
            job.Run(path, new Transfer(), CancellationToken.None);
            job.Reply("done");
            server.Dispose();
            relay.GetAwaiter().GetResult();
        }
    }
}
