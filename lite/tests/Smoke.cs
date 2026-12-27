using System;
using System.Net;
using System.Threading;
class Smoke {
    static void Main(string[] args) {
        WebRequest.DefaultWebProxy = null;
        ServicePointManager.DefaultConnectionLimit = 32;
        new Transfer().Run(args[0], args[1], CancellationToken.None).GetAwaiter().GetResult();
    }
}
