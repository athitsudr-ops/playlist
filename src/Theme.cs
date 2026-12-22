using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace EmuLauncher
{
    // Two flat greyscale palettes; the light one uses neutral greys, never pure white. The XAML looks these up as dynamic resources, so switching is immediate.
    public static class Theme
    {
        public static bool Light { get; private set; }

        //                                                            dark         light
        static readonly Dictionary<string, string[]> Colors = new Dictionary<string, string[]>
        {
            { "Bg",        new[] { "#FF050505", "#FFBEBEBE" } }, // window
            { "Ink",       new[] { "#FFFFFFFF", "#FF0A0A0A" } }, // text
            { "Soft",      new[] { "#FFA6A6A6", "#FF434343" } }, // secondary text
            { "Accent",    new[] { "#FFFFFFFF", "#FF0A0A0A" } }, // main button and selection
            { "OnAccent",  new[] { "#FF000000", "#FFF0F0F0" } },
            { "Line",      new[] { "#33FFFFFF", "#52000000" } },
            { "Fill",      new[] { "#17FFFFFF", "#8CECECEC" } }, // buttons and boxes
            { "FillHover", new[] { "#33FFFFFF", "#FFEDEDED" } },
            { "Popup",     new[] { "#FF171717", "#FFE2E2E2" } }, // menus and dialogs
            { "Card",      new[] { "#FF121212", "#FFDDDDDD" } },
            { "Veil",      new[] { "#99000000", "#A6E8E8E8" } }, // see-through caption on a cover
            { "ArtFill",   new[] { "#FF2B2B2B", "#FFB4B4B4" } }, // artwork without a cover
            { "ArtShape",  new[] { "#FF505050", "#FF8E8E8E" } },
            { "Scroll",    new[] { "#80FFFFFF", "#80000000" } },
        };

        public static void Apply(Window win, string name)
        {
            Light = name == "light";
            foreach (var c in Colors)
            {
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c.Value[Light ? 1 : 0]));
                brush.Freeze();
                win.Resources[c.Key] = brush;
            }
        }
    }
}
