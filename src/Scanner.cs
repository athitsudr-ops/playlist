using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace EmuLauncher
{
    // Reads 2048-byte logical sectors from .iso, raw .bin/.img and .cso images.
    class DiscReader : IDisposable
    {
        readonly FileStream fs;
        readonly int sectorSize = 2048, dataOffset;
        readonly bool cso;
        readonly uint csoBlock;
        readonly int csoAlign;
        readonly bool valid;

        public DiscReader(string path)
        {
            fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var head = ReadAt(0, 24);
            if (head != null && Encoding.ASCII.GetString(head, 0, 4) == "CISO")
            {
                cso = true;
                csoBlock = BitConverter.ToUInt32(head, 16);
                csoAlign = head[21];
                valid = csoBlock >= 2048 && csoBlock <= 1 << 20 && IsVolume(Sector(16));
                return;
            }
            foreach (var f in new[] { new[] { 2048, 0 }, new[] { 2352, 24 }, new[] { 2352, 16 } })
            {
                sectorSize = f[0];
                dataOffset = f[1];
                if (IsVolume(Sector(16))) { valid = true; return; }
            }
        }

        static bool IsVolume(byte[] s) { return s != null && Encoding.ASCII.GetString(s, 1, 5) == "CD001"; }

        byte[] ReadAt(long pos, int count)
        {
            if (pos < 0 || pos + count > fs.Length) return null;
            fs.Position = pos;
            var buf = new byte[count];
            int got = 0;
            while (got < count)
            {
                int n = fs.Read(buf, got, count - got);
                if (n <= 0) return null;
                got += n;
            }
            return buf;
        }

        byte[] Sector(long n)
        {
            if (!cso) return ReadAt(n * sectorSize + dataOffset, 2048);
            long block = n * 2048 / csoBlock;
            var idx = ReadAt(24 + block * 4, 8);
            if (idx == null) return null;
            uint a = BitConverter.ToUInt32(idx, 0), b = BitConverter.ToUInt32(idx, 4);
            long start = (long)(a & 0x7fffffff) << csoAlign, end = (long)(b & 0x7fffffff) << csoAlign;
            if (end <= start || end - start > 1 << 21) return null;
            var raw = ReadAt(start, (int)Math.Min(end - start, fs.Length - start));
            if (raw == null) return null;
            var plain = new byte[csoBlock];
            if ((a & 0x80000000) != 0) Array.Copy(raw, plain, Math.Min(raw.Length, plain.Length));
            else
                using (var d = new DeflateStream(new MemoryStream(raw), CompressionMode.Decompress))
                {
                    int got = 0, r;
                    while (got < plain.Length && (r = d.Read(plain, got, plain.Length - got)) > 0) got += r;
                }
            var result = new byte[2048];
            Array.Copy(plain, (int)(n * 2048 % csoBlock), result, 0, 2048);
            return result;
        }

        public string DetectSystem()
        {
            if (!valid) return null;
            var pvd = Sector(16);
            var systemId = Encoding.ASCII.GetString(pvd, 8, 32);
            if (systemId.StartsWith("PSP GAME")) return "psp";

            long dir = BitConverter.ToUInt32(pvd, 158);
            int sectors = (int)Math.Min(64, (BitConverter.ToUInt32(pvd, 166) + 2047) / 2048);
            for (int i = 0; i < sectors; i++)
            {
                var s = Sector(dir + i);
                if (s == null) break;
                for (int p = 0; p < 2048 - 33 && s[p] >= 34; p += s[p])
                {
                    int len = s[p + 32];
                    if (p + 33 + len > 2048) break;
                    var name = Encoding.ASCII.GetString(s, p + 33, len).ToUpperInvariant();
                    if (name.StartsWith("SYSTEM.CNF"))
                    {
                        var cnf = Sector(BitConverter.ToUInt32(s, p + 2));
                        if (cnf == null) return null;
                        var text = Encoding.ASCII.GetString(cnf).ToUpperInvariant();
                        return text.Contains("BOOT2") ? "ps2" : text.Contains("BOOT") ? "ps1" : null;
                    }
                    if (name.StartsWith("PSX.EXE")) return "ps1";
                }
            }
            return null;
        }

        // A whole file by its path on the disc; null when it is not there or larger than max
        public byte[] ReadFile(string path, int max)
        {
            if (!valid) return null;
            var pvd = Sector(16);
            long at = BitConverter.ToUInt32(pvd, 158), size = BitConverter.ToUInt32(pvd, 166);
            var names = path.Split('\\');
            for (int n = 0; n < names.Length; n++)
            {
                bool found = false;
                for (long i = 0; i < Math.Min(256, (size + 2047) / 2048) && !found; i++)
                {
                    var s = Sector(at + i);
                    if (s == null) return null;
                    for (int p = 0; p < 2048 - 33 && s[p] >= 34; p += s[p])
                    {
                        int len = s[p + 32];
                        if (p + 33 + len > 2048) break;
                        bool folder = (s[p + 25] & 2) != 0;
                        if (folder != (n < names.Length - 1) || !Encoding.ASCII.GetString(s, p + 33, len).Split(';')[0].TrimEnd('.').Equals(names[n], StringComparison.OrdinalIgnoreCase)) continue;
                        at = BitConverter.ToUInt32(s, p + 2);
                        size = BitConverter.ToUInt32(s, p + 10);
                        found = true;
                        break;
                    }
                }
                if (!found) return null;
            }
            if (size > max) return null;
            var file = new byte[size];
            for (long done = 0; done < size; done += 2048)
            {
                var s = Sector(at + done / 2048);
                if (s == null) return null;
                Array.Copy(s, 0, file, done, Math.Min(2048, size - done));
            }
            return file;
        }

        public void Dispose() { fs.Dispose(); }
    }

    public class ScanResult
    {
        public List<Game> Games = new List<Game>();
        public int Unknown;
        public List<string> Errors = new List<string>();
    }

    public static class Scanner
    {
        static readonly string[] DiscExts = { ".iso", ".bin", ".img", ".mdf", ".cue", ".chd", ".cso", ".pbp", ".m3u" };
        static readonly string[] ImageExts = { ".png", ".jpg", ".jpeg", ".webp", ".bmp" };

        // the types of file that can hold a game of this system, for the dialog that chooses files
        public static IEnumerable<string> TypesOf(GameSystem s)
        {
            switch (s.Id)
            {
                case "ps1": return s.Extensions.Union(new[] { ".cue", ".bin", ".img", ".mdf", ".iso", ".chd", ".pbp", ".m3u" });
                case "ps2": return s.Extensions.Union(new[] { ".iso", ".bin", ".img", ".mdf", ".cue", ".chd", ".cso", ".m3u" });
                case "psp": return s.Extensions.Union(new[] { ".iso", ".cso", ".pbp", ".chd" });
                case "pc": return PcGame.Types;
                case "3ds": return s.Extensions; // has to be unzipped first
                default: return s.Own ? s.Extensions : s.Extensions.Union(new[] { ".zip" });
            }
        }

        // page: takes the files that do not say which system they are for, if it can open their type
        public static ScanResult Scan(IEnumerable<string> paths, GameSystem page = null)
        {
            var result = new ScanResult();
            var files = new List<string>();
            foreach (var p in paths)
            {
                if (Directory.Exists(p)) Walk(p, files, result);
                else if (File.Exists(p)) files.Add(Path.GetFullPath(p));
                else result.Errors.Add(L.F("Not found: {0}", p));
            }

            // Tracks named by a .cue and discs named by a .m3u belong to that entry, not to the grid.
            var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in files.Where(f => HasExt(f, ".cue") || HasExt(f, ".m3u")))
                foreach (var r in References(f)) covered.Add(r);
            foreach (var f in files.Where(f => HasExt(f, ".m3u")))
                foreach (var r in References(f).Where(r => HasExt(r, ".cue") && File.Exists(r)))
                    foreach (var t in References(r)) covered.Add(t);

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in files)
            {
                if (covered.Contains(f)) continue;
                var ext = Path.GetExtension(f).ToLowerInvariant();
                bool direct = InOrder().Any(s => s.Extensions.Contains(ext));
                if (!direct && ext != ".zip" && !DiscExts.Contains(ext)) continue;
                string system = null;
                try { system = Identify(f, ext); }
                catch (Exception ex) { result.Errors.Add(Path.GetFileName(f) + ": " + ex.Message); continue; }
                if (system == null && page != null && (page.Own || ext != ".zip") && TypesOf(page).Contains(ext)) system = page.Id;
                if (system == null)
                {
                    result.Unknown++;
                    continue;
                }
                var target = f;
                if (system == "ps2" && ext == ".cue") // PCSX2 opens the .bin, not the .cue
                    target = References(f).FirstOrDefault(File.Exists) ?? f;
                if (!seen.Add(target)) continue;
                result.Games.Add(new Game
                {
                    Path = target, SystemId = system, Title = Titles.FromPath(f), CoverPath = FindCover(f, system)
                });
            }
            return result;
        }

        static void Walk(string dir, List<string> files, ScanResult result)
        {
            try
            {
                files.AddRange(Directory.GetFiles(dir));
                foreach (var d in Directory.GetDirectories(dir))
                    if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0) Walk(d, files, result);
            }
            catch (UnauthorizedAccessException) { result.Errors.Add(L.F("No permission to open {0}", dir)); }
            catch (IOException ex) { result.Errors.Add(dir + ": " + ex.Message); }
        }

        static bool HasExt(string f, string ext) { return f.EndsWith(ext, StringComparison.OrdinalIgnoreCase); }

        internal static IEnumerable<string> References(string listFile)
        {
            var found = new List<string>();
            var dir = Path.GetDirectoryName(listFile);
            string[] lines;
            try { lines = File.ReadAllLines(listFile); }
            catch (IOException) { return found; }
            catch (UnauthorizedAccessException) { return found; }
            foreach (var line in lines)
            {
                string name = null;
                if (HasExt(listFile, ".cue"))
                {
                    var m = Regex.Match(line, "^\\s*FILE\\s+(?:\"([^\"]+)\"|(\\S+))", RegexOptions.IgnoreCase);
                    if (m.Success) name = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                }
                else if (line.Trim().Length > 0 && !line.StartsWith("#")) name = line.Trim();
                if (name == null) continue;
                try { found.Add(Path.GetFullPath(Path.Combine(dir, name))); }
                catch (ArgumentException) { }
                catch (NotSupportedException) { }
            }
            return found;
        }

        // the user's own systems go first, then the ones that are shown, and removed ones last
        static IEnumerable<GameSystem> InOrder()
        {
            return GameSystem.All.Where(s => !(s.Own && s.Removed)).OrderBy(s => s.Own ? 0 : s.Removed ? 2 : 1);
        }

        static string Identify(string f, string ext)
        {
            var own = InOrder().Where(s => s.Own && s.Extensions.Contains(ext)).ToList();
            // the folder settles it; without one, a type that several systems share is looked into first
            var mine = own.FirstOrDefault(s => s.InFolder(f)) ?? (ext == ".zip" || DiscExts.Contains(ext) ? null : own.FirstOrDefault());
            if (mine != null) return mine.Id;
            var known = IdentifyKnown(f, ext);
            return known ?? own.Where(s => s.Folder == null).Select(s => s.Id).FirstOrDefault(); // one with a folder of its own keeps to it
        }

        static string IdentifyKnown(string f, string ext)
        {
            foreach (var s in InOrder().Where(s => !s.Own))
                if (s.Extensions.Contains(ext)) return s.Id;

            switch (ext)
            {
                case ".zip":
                    using (var zip = ZipFile.OpenRead(f))
                        foreach (var e in zip.Entries)
                        {
                            var inner = Path.GetExtension(e.FullName).ToLowerInvariant();
                            foreach (var s in InOrder())
                                if (s.Extensions.Contains(inner))
                                {
                                    if (s.Id == "3ds") throw new InvalidDataException(L.T("unzip this 3DS game first"));
                                    return s.Id;
                                }
                        }
                    return null; // zipped discs cannot be opened by the disc emulators
                case ".cue":
                    var track = References(f).FirstOrDefault(File.Exists);
                    return (track == null ? null : ReadDisc(track)) ?? Hint(f, "ps1", "ps2");
                case ".m3u":
                    var disc = References(f).FirstOrDefault(File.Exists);
                    return disc == null || HasExt(disc, ".m3u") ? null : Identify(disc, Path.GetExtension(disc).ToLowerInvariant());
                case ".pbp":
                    return IdentifyPbp(f);
                case ".chd":
                    return Hint(f, "ps1", "ps2", "psp") ?? IdentifyChd(f);
                default:
                    return ReadDisc(f) ?? Hint(f, "ps1", "ps2", "psp");
            }
        }

        static string ReadDisc(string f)
        {
            using (var d = new DiscReader(f)) return d.DetectSystem();
        }

        static string IdentifyPbp(string f)
        {
            using (var r = new BinaryReader(File.OpenRead(f)))
            {
                if (r.BaseStream.Length < 40 || r.ReadUInt32() != 0x50425000) return null;
                r.BaseStream.Position = 36;
                r.BaseStream.Position = r.ReadUInt32();
                var tag = Encoding.ASCII.GetString(r.ReadBytes(8));
                return tag.StartsWith("PSISOIMG") || tag.StartsWith("PSTITLE") ? "ps1" : "psp";
            }
        }

        // A CHD does not name its console, so go by size: more than a CD holds means DVD.
        static string IdentifyChd(string f)
        {
            using (var r = new BinaryReader(File.OpenRead(f)))
            {
                var head = r.ReadBytes(40);
                if (head.Length < 40 || Encoding.ASCII.GetString(head, 0, 8) != "MComprHD") return null;
                long size = 0;
                for (int i = 32; i < 40; i++) size = size << 8 | head[i];
                return size > 900L * 1024 * 1024 ? "ps2" : "ps1";
            }
        }

        static string Hint(string f, params string[] allowed)
        {
            var dir = new DirectoryInfo(Path.GetDirectoryName(f));
            for (; dir != null; dir = dir.Parent)
            {
                var name = dir.Name.ToLowerInvariant();
                foreach (var id in allowed)
                    if (GameSystem.Get(id).FolderHints.Contains(name)) return id;
            }
            return null;
        }

        static string FindCover(string rom, string system)
        {
            var name = Path.GetFileNameWithoutExtension(rom);
            foreach (var dir in new[] { Path.GetDirectoryName(rom), Path.Combine(Store.AppDir, "covers", system) })
                foreach (var ext in ImageExts)
                {
                    var p = Path.Combine(dir, name + ext);
                    if (File.Exists(p)) return p;
                }
            return null;
        }
    }
}
