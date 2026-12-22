using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EmuLauncher
{
    // Enlarges small box scans four times with Real-ESRGAN, on this PC's own graphics card.
    // The original cover is never changed; the large copy is kept next to it in covers\hd.
    static class Upscale
    {
        const int BigEnough = 1000; // pixels on the longer side
        static readonly string Tool = Path.Combine(Store.AppDir, @"tools\realesrgan\realesrgan-ncnn-vulkan.exe");
        static string Dir { get { return Path.Combine(Store.DataDir, "covers", "hd"); } }

        public static bool Enabled = true;
        public static bool Found { get { return File.Exists(Tool); } }

        // named after the content's path, size and date, so a replaced cover gets a new copy
        static string Key(string cover)
        {
            var f = new FileInfo(cover);
            var id = f.FullName.ToLowerInvariant() + "|" + f.Length + "|" + f.LastWriteTimeUtc.Ticks;
            using (var sha = SHA1.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(id))).Replace("-", "").Substring(0, 24);
        }

        // The large copy of a cover, or null.
        public static string Existing(string cover)
        {
            try
            {
                if (!File.Exists(cover)) return null;
                var file = Path.Combine(Dir, Key(cover));
                return File.Exists(file + ".jpg") ? file + ".jpg" : File.Exists(file + ".png") ? file + ".png" : null;
            }
            catch (Exception) { return null; }
        }

        // Blocking; run it in the background. False when the cover is large already or could not be enlarged.
        public static bool Make(string cover)
        {
            int width, height;
            using (var s = File.OpenRead(cover))
            {
                var frame = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                width = frame.PixelWidth;
                height = frame.PixelHeight;
            }
            if (Math.Max(width, height) >= BigEnough) return false;

            Directory.CreateDirectory(Dir);
            var dest = Path.Combine(Dir, Key(cover));
            var raw = dest + ".tmp.png";
            try
            {
                // small tiles keep the graphics card free for the interface in between
                var info = new ProcessStartInfo(Tool, "-i \"" + cover + "\" -o \"" + raw + "\" -n realesrgan-x4plus -s 4 -t 128 -f png")
                {
                    UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(Tool)
                };
                using (var p = Process.Start(info))
                {
                    try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { } // it may have finished already
                    if (!p.WaitForExit(120000)) { p.Kill(); p.WaitForExit(5000); return false; }
                    if (p.ExitCode != 0 || !File.Exists(raw)) return false;
                }
                bool clear;
                using (var s = File.OpenRead(raw))
                {
                    var frame = BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
                    if (frame.PixelWidth != width * 4 || frame.PixelHeight != height * 4) return false;
                    clear = frame.Format == PixelFormats.Bgra32 || frame.Format == PixelFormats.Pbgra32 || frame.Format == PixelFormats.Rgba64; // has transparency, which JPEG cannot keep
                    if (!clear)
                    {
                        var jpeg = new JpegBitmapEncoder { QualityLevel = 93 };
                        jpeg.Frames.Add(BitmapFrame.Create(frame));
                        using (var o = File.Create(dest + ".tmp")) jpeg.Save(o);
                    }
                }
                if (clear) File.Move(raw, dest + ".png");
                else File.Move(dest + ".tmp", dest + ".jpg");
                return true;
            }
            finally
            {
                try { File.Delete(raw); File.Delete(dest + ".tmp"); } catch (IOException) { }
            }
        }
    }
}
