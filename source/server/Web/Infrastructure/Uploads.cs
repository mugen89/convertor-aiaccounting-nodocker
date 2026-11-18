using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace SchetiSalesConvertor.Web.Infrastructure
{
    // The engine's importers take a FILE PATH (they were written against an
    // OpenFileDialog), so an upload is written to a private temp folder first
    // and the importer is pointed at it. The token lets a two-step flow — the
    // dynamic import reads the header row, the user maps columns, then imports
    // — reuse the same file without uploading it twice.
    public sealed class UploadedFile
    {
        public string Token { get; set; }
        public string Path { get; set; }
        public string FileName { get; set; }
        public DateTime SavedUtc { get; set; }
    }

    public static class Uploads
    {
        private static readonly string Root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "scheti-uploads");
        private static readonly ConcurrentDictionary<string, UploadedFile> Files =
            new ConcurrentDictionary<string, UploadedFile>(StringComparer.Ordinal);

        private static readonly TimeSpan Keep = TimeSpan.FromHours(36);

        // 60 MB is far beyond any accounting export; it only stops a stray
        // multi-gigabyte drop from filling the disk.
        public const long MaxBytes = 60L * 1024 * 1024;

        public static async Task<UploadedFile> SaveAsync(IFormFile file)
        {
            if (file == null || file.Length == 0)
                throw new ApiException("Не е избран файл.");
            if (file.Length > MaxBytes)
                throw new ApiException("Файлът е твърде голям.");

            string token = Guid.NewGuid().ToString("N");
            string dir = System.IO.Path.Combine(Root, token);
            Directory.CreateDirectory(dir);

            string safeName = SafeName(file.FileName);
            string path = System.IO.Path.Combine(dir, safeName);
            using (var fs = File.Create(path))
                await file.CopyToAsync(fs);

            var up = new UploadedFile { Token = token, Path = path, FileName = file.FileName ?? safeName, SavedUtc = DateTime.UtcNow };
            Files[token] = up;
            return up;
        }

        public static async Task<List<UploadedFile>> SaveAllAsync(IFormFileCollection files)
        {
            var list = new List<UploadedFile>();
            if (files == null) return list;
            foreach (var f in files)
                list.Add(await SaveAsync(f));
            return list;
        }

        public static UploadedFile Find(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            UploadedFile up;
            if (Files.TryGetValue(token, out up) && File.Exists(up.Path)) return up;
            return null;
        }

        public static UploadedFile Require(string token)
        {
            var up = Find(token);
            if (up == null)
                throw new ApiException("Каченият файл вече не е наличен. Изберете го отново.");
            return up;
        }

        // Forget one upload now and delete its folder — with anything a lane
        // wrote next to it (the OK_ / Issues_ halves of „Раздели файла"). For a
        // lane that keeps nothing between visits (AI Чуждестранни разходи); the
        // sweep below does the same for everything else after Keep.
        public static void Discard(UploadedFile up)
        {
            if (up == null) return;
            if (!string.IsNullOrEmpty(up.Token)) Files.TryRemove(up.Token, out _);
            try
            {
                string dir = System.IO.Path.GetDirectoryName(up.Path);
                if (!string.IsNullOrEmpty(dir) && dir.StartsWith(Root, StringComparison.Ordinal))
                    Directory.Delete(dir, true);
            }
            catch { }
        }

        public static void Sweep()
        {
            var cutoff = DateTime.UtcNow - Keep;
            foreach (var kv in Files.ToArray())
            {
                if (kv.Value.SavedUtc >= cutoff) continue;
                Files.TryRemove(kv.Key, out _);
                try { Directory.Delete(System.IO.Path.GetDirectoryName(kv.Value.Path), true); } catch { }
            }
        }

        private static string SafeName(string name)
        {
            string n = System.IO.Path.GetFileName(name ?? "file");
            if (string.IsNullOrWhiteSpace(n)) n = "file";
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
            n = n.Replace('\\', '_').Replace('/', '_');
            return n.Length > 120 ? n.Substring(n.Length - 120) : n;
        }
    }
}
