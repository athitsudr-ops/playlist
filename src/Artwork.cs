using System;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EmuLauncher
{
    // The large picture on the home page, prepared in the background at the size it is shown.
    static class Artwork
    {
        public static BitmapSource Make(string cover, string wide, int width, int height)
        {
            var c = Load(cover, 0);
            double scale = Math.Max((double)width / c.PixelWidth, (double)height / c.PixelHeight);
            if (scale > 1.25 && wide != null && File.Exists(wide))
            {
                // the cover would have to be blown up: use the game's wide artwork, if there is something to see in it
                try
                {
                    double focus = Focus(Load(wide, 192), (double)width / height);
                    if (focus >= 0) return Crop(Load(wide, 0), (double)width / height, focus);
                }
                catch (Exception) { } // a damaged file: the cover still works
            }
            return scale > 1.15 ? Enlarge(c, Math.Min(scale, 4)) : c;
        }

        static BitmapSource Load(string path, int width)
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            if (width > 0) b.DecodePixelWidth = width;
            b.UriSource = new Uri(path);
            b.EndInit();
            b.Freeze();
            return b;
        }

        // The left part of the picture fades out on the page, so the subject goes a little right of the middle.
        static BitmapSource Crop(BitmapSource b, double aspect, double focus)
        {
            int w = Math.Min(b.PixelWidth, (int)(b.PixelHeight * aspect));
            int x = (int)Math.Max(0, Math.Min(b.PixelWidth - w, focus * b.PixelWidth - w * 0.58));
            var cut = new CroppedBitmap(b, new Int32Rect(x, 0, w, b.PixelHeight));
            var copy = new WriteableBitmap(cut); // lets go of the full picture
            copy.Freeze();
            return copy;
        }

        static byte[] Pixels(BitmapSource b)
        {
            var f = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
            var px = new byte[b.PixelWidth * b.PixelHeight * 4];
            f.CopyPixels(px, b.PixelWidth * 4, 0);
            return px;
        }

        // Where the subject is, from 0 (left) to 1 (right): the region that differs most from its surroundings.
        // Returns -1 for artwork that is almost black.
        internal static double Focus(BitmapSource b, double aspect)
        {
            int w = b.PixelWidth, h = b.PixelHeight;
            var px = Pixels(b);
            var column = new double[w];
            double light = 0;
            for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    int i = (y * w + x) * 4;
                    double edge = 0;
                    for (int c = 0; c < 3; c++)
                    {
                        light += px[i + c];
                        edge += Math.Abs(px[i + 4 + c] - px[i - 4 + c]) + 0.5 * Math.Abs(px[i + w * 4 + c] - px[i - w * 4 + c]);
                    }
                    column[x] += Math.Min(edge, 260) * (1.15 - 0.4 * y / h); // faces are higher up than feet and foregrounds
                }
            if (light / (w * h * 3.0) < 14) return -1;

            double reach = Math.Max(8, h * Math.Min(aspect, 1) * 0.42), best = 0, at = w / 2.0;
            for (int x = 0; x < w; x++)
            {
                double sum = 0;
                for (int k = Math.Max(0, (int)(x - reach)); k < Math.Min(w, x + reach); k++) sum += column[k] * (1 - Math.Abs(k - x) / reach);
                double middle = (x - w / 2.0) / w;
                sum *= 1 - 0.8 * middle * middle; // when in doubt, stay near the middle
                if (sum > best) { best = sum; at = x; }
            }
            return at / w;
        }

        // Lanczos resampling with a light sharpening pass: small scans of old boxes stay crisp instead of going soft.
        static BitmapSource Enlarge(BitmapSource b, double scale)
        {
            int w = b.PixelWidth, h = b.PixelHeight, nw = (int)(w * scale), nh = (int)(h * scale);
            var src = Pixels(b);
            var line = new float[nw * h * 4];
            var wx = Weights(w, nw);
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < nw; x++)
                    for (int c = 0; c < 4; c++)
                    {
                        float sum = 0;
                        for (int k = 0; k < 6; k++) sum += src[(y * w + wx.At[x * 6 + k]) * 4 + c] * wx.Share[x * 6 + k];
                        line[(y * nw + x) * 4 + c] = sum;
                    }
            });
            var big = new float[nw * nh * 4];
            var wy = Weights(h, nh);
            Parallel.For(0, nh, y =>
            {
                for (int i = 0; i < nw * 4; i++)
                {
                    float sum = 0;
                    for (int k = 0; k < 6; k++) sum += line[wy.At[y * 6 + k] * nw * 4 + i] * wy.Share[y * 6 + k];
                    big[y * nw * 4 + i] = Math.Max(0, Math.Min(255, sum));
                }
            });
            var result = new byte[nw * nh * 4];
            int r = Math.Max(1, (int)Math.Round(scale * 0.7)) * 4, rows = r * nw;
            Parallel.For(0, nh, y =>
            {
                for (int i = 0; i < nw * 4; i++)
                {
                    int at = y * nw * 4 + i;
                    float v = big[at];
                    if (i % 4 != 3 && y >= r / 4 && y < nh - r / 4 && i >= r && i < nw * 4 - r)
                    {
                        float a = big[at - r], c = big[at + r], d = big[at - rows], e = big[at + rows];
                        float low = Math.Min(v, Math.Min(Math.Min(a, c), Math.Min(d, e))), high = Math.Max(v, Math.Max(Math.Max(a, c), Math.Max(d, e)));
                        v = Math.Max(low, Math.Min(high, v + 0.9f * (v - (a + c + d + e) / 4))); // never beyond its neighbours: no halos
                    }
                    result[at] = (byte)(v + 0.5f);
                }
            });
            var image = BitmapSource.Create(nw, nh, 96, 96, PixelFormats.Bgra32, null, result, nw * 4);
            image.Freeze();
            return image;
        }

        class Table { public int[] At; public float[] Share; }

        static Table Weights(int from, int to)
        {
            var t = new Table { At = new int[to * 6], Share = new float[to * 6] };
            for (int i = 0; i < to; i++)
            {
                double p = (i + 0.5) * from / to - 0.5, sum = 0;
                int first = (int)Math.Floor(p) - 2;
                for (int k = 0; k < 6; k++)
                {
                    double d = p - (first + k), s = Math.Abs(d) < 1e-6 ? 1 : Math.Abs(d) >= 3 ? 0 : 3 * Math.Sin(Math.PI * d) * Math.Sin(Math.PI * d / 3) / (Math.PI * Math.PI * d * d);
                    t.At[i * 6 + k] = Math.Max(0, Math.Min(from - 1, first + k));
                    t.Share[i * 6 + k] = (float)s;
                    sum += s;
                }
                for (int k = 0; k < 6; k++) t.Share[i * 6 + k] /= (float)sum;
            }
            return t;
        }
    }

    // Steam keeps small covers on the PC (300 x 450). The full-size ones come from Steam's own image server;
    // the game's Steam number is all that is sent.
    static class SteamArt
    {
        const string Server = "https://shared.steamstatic.com/store_item_assets/steam/apps/";
        static string Dir { get { return Path.Combine(Store.DataDir, "covers", "steam"); } }

        public static string CoverPath(string id) { return Path.Combine(Dir, id + ".jpg"); }
        public static string WidePath(string id) { return Path.Combine(Dir, id + "-wide.jpg"); }
        public static bool Owns(string path) { return path != null && path.StartsWith(Dir + "\\", StringComparison.OrdinalIgnoreCase); }

        public static bool Wanted(string id, bool withWide) { return Lacks(CoverPath(id)) || withWide && Lacks(WidePath(id)); }

        static bool Lacks(string file)
        {
            if (File.Exists(file)) return false;
            var none = file + ".none"; // not on the server: ask again after a month
            return !File.Exists(none) || DateTime.UtcNow - File.GetLastWriteTimeUtc(none) > TimeSpan.FromDays(30);
        }

        // Blocking; run it in the background. True when something new arrived.
        public static bool Fetch(string id, bool withWide)
        {
            // newer games keep each picture in a folder with a random name; Steam's local copy tells which
            string cover = null, wide = null;
            var local = Path.Combine(Steam.Root, @"appcache\librarycache", id);
            if (Directory.Exists(local))
                foreach (var f in Directory.GetFiles(local, "library_*.jpg", SearchOption.AllDirectories))
                {
                    var folder = Path.GetFileName(Path.GetDirectoryName(f));
                    if (!Regex.IsMatch(folder, "^[0-9a-f]{40}$")) continue;
                    var name = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                    var url = id + "/" + folder + "/" + name + "_2x.jpg";
                    if (name == "library_hero") wide = url;
                    else if (name == "library_600x900" || (name == "library_capsule" && cover == null)) cover = url;
                }
            bool a = Get(CoverPath(id), 500, CoverUrls(id, cover));
            bool b = withWide && Get(WidePath(id), 1900, new[] { wide, id + "/library_hero_2x.jpg", id + "/library_hero.jpg" });
            return a || b;
        }

        // one after another, so the store is only asked when the usual places have nothing
        static System.Collections.Generic.IEnumerable<string> CoverUrls(string id, string known)
        {
            yield return known;
            yield return id + "/library_600x900_2x.jpg";
            yield return SteamWeb.StoreCover(id);
        }

        static bool Get(string dest, int least, System.Collections.Generic.IEnumerable<string> urls)
        {
            if (!Lacks(dest)) return false;
            foreach (var url in urls)
            {
                if (url == null) continue;
                byte[] data;
                try { data = Covers.Bytes(Server + url); }
                catch (WebException ex)
                {
                    var r = ex.Response as HttpWebResponse;
                    if (r != null && r.StatusCode == HttpStatusCode.NotFound) continue;
                    throw;
                }
                using (var m = new MemoryStream(data))
                    if (BitmapDecoder.Create(m, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0].PixelWidth < least) continue;
                Directory.CreateDirectory(Dir);
                File.WriteAllBytes(dest + ".tmp", data);
                File.Move(dest + ".tmp", dest);
                return true;
            }
            Directory.CreateDirectory(Dir);
            File.WriteAllText(dest + ".none", "");
            File.SetLastWriteTimeUtc(dest + ".none", DateTime.UtcNow);
            return false;
        }
    }
}
