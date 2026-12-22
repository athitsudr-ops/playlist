using System;
using System.IO.Packaging;
using System.Windows.Media;

namespace EmuLauncher
{
    // The two typefaces built into the program: JetBrains Mono for Latin, IBM Plex Sans Thai for the Thai it lacks.
    public static class AppFont
    {
        public static readonly FontFamily Main = Load();

        static FontFamily Load()
        {
            string scheme = PackUriHelper.UriSchemePack; // registers pack: addresses
            return new FontFamily(new Uri(scheme + "://application:,,,/EmuLauncher;component/"),
                "./fonts/#JetBrains Mono, ./fonts/#IBM Plex Sans Thai, Consolas, Leelawadee UI");
        }
    }
}