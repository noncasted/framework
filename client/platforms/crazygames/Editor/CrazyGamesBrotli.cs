using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Internal;

namespace Global.Publisher.CrazyGames
{
    // Repack the startup payloads after Unity's build and its submodule stripping have finished.
    public static class CrazyGamesBrotli
    {
        private const string UnityMarker = "UnityWeb Compressed Content (brotli)";
        private const int TimeoutMilliseconds = 180000;
        private static readonly ILog _log = Logs.Of(typeof(CrazyGamesBrotli));

        public static void Recompress(string output)
        {
            var build = Path.GetFullPath(Path.Combine(output, "Build"));

            foreach (var pattern in new[] { "*.wasm.br", "*.data.br", "*.framework.js.br" })
            {
                var file = Directory.GetFiles(build, pattern).Single();
                RecompressFile(file, build);
            }
        }

        private static void RecompressFile(string file, string build)
        {
            var work = Path.Combine(build, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);

            try
            {
                File.Copy(file, Path.Combine(work, "original.br"));
                Run(work, "-d -o original original.br");

                var marker = Convert.ToBase64String(Encoding.ASCII.GetBytes(UnityMarker));
                Run(work, $"-q 11 -w 24 -C {marker} -o packed.br original");

                var packed = Path.Combine(work, "packed.br");
                var previousSize = new FileInfo(file).Length;
                var size = new FileInfo(packed).Length;
                if (size >= previousSize)
                    return;

                Run(work, $"-d -C {marker} -o unpacked packed.br");
                var original = File.ReadAllBytes(Path.Combine(work, "original"));
                var unpacked = File.ReadAllBytes(Path.Combine(work, "unpacked"));
                if (!original.AsSpan().SequenceEqual(unpacked))
                    throw new InvalidOperationException($"Brotli round trip changed {file}");

                File.Replace(packed, file, null);
                _log.Info("Recompressed {File} from {PreviousSize} to {Size} bytes",
                    Path.GetFileName(file), previousSize, size);
            }
            finally
            {
                Directory.Delete(work, true);
            }
        }

        private static void Run(string directory, string arguments)
        {
            using var process = Process.Start(new ProcessStartInfo("brotli", arguments)
            {
                WorkingDirectory = directory,
                UseShellExecute = false,
                RedirectStandardError = true,
                CreateNoWindow = true
            });
            var error = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(TimeoutMilliseconds))
            {
                process.Kill();
                process.WaitForExit();
                throw new TimeoutException($"Brotli did not finish: {arguments}");
            }

            if (process.ExitCode != 0)
                throw new InvalidOperationException($"Brotli failed: {arguments}\n{error.GetAwaiter().GetResult()}");
        }
    }
}
