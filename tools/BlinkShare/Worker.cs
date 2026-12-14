using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// No WPF, UI, updater, environment discovery or public URL opening.
// Standard input is a private pipe opened by One after explicit confirmation.
internal static class OneBlinkWorker
{
    private static int Main()
    {
        try
        {
            // Match the standalone Blink HTTPS probe when hosted under .NET Framework.
            System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12;
            Console.InputEncoding = new UTF8Encoding(false, true);
            Console.OutputEncoding = new UTF8Encoding(false);
            var protocol = Console.ReadLine();
            if (protocol != "ONE-BLINK/1" && protocol != "ONE-BLINK/LHR/1") return 2;
            var provider = protocol == "ONE-BLINK/LHR/1" ? "localhost.run" : "Cloudflare";
            int count;
            if (!int.TryParse(Console.ReadLine(), NumberStyles.None, CultureInfo.InvariantCulture, out count) ||
                count < 1 || count > 128) return 2;
            var files = new string[count];
            long chars = 0;
            for (int i = 0; i < count; i++)
            {
                var line = Console.ReadLine();
                if (line == null || line.Length > 44000) return 2;
                files[i] = Console.InputEncoding.GetString(Convert.FromBase64String(line));
                chars += files[i].Length;
                if (chars > 24000 || !IsRegularLocalFile(files[i])) return 2;
            }
            using (var session = new Session(files, false, DateTime.MaxValue, true))
            using (var link = new Link(session, provider))
            {
                var ended = new CancellationTokenSource();
                // When One exits/crashes, EOF stops both the loopback session and outbound tunnel.
                var pipe = new Thread(delegate() { try { Console.ReadLine(); } finally { ended.Cancel(); } });
                pipe.IsBackground = true;
                pipe.Start();
                var keep = Task.Delay(Timeout.Infinite, ended.Token);
                var run = link.Run((url, _) => Console.WriteLine(url == null ? "PENDING" : "READY " + url));
                return Task.WhenAny(keep, run).GetAwaiter().GetResult() == run ? 1 : 0;
            }
        }
        catch (Exception) { return 1; }
    }

    private static bool IsRegularLocalFile(string path)
    {
        if (path.Length < 3 || !char.IsLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
            path.IndexOf(':', 2) >= 0 || !String.Equals(path, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
            return false;
        var file = new FileInfo(path);
        if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0 ||
            new DriveInfo(Path.GetPathRoot(path)).DriveType == DriveType.Network) return false;
        for (var dir = file.Directory; dir != null; dir = dir.Parent)
            if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) return false;
        return true;
    }
}
