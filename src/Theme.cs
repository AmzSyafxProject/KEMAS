// KEMAS - themes (dark / light / system) and the vector logo
using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Kemas
{
    public static class Theme
    {
        public static bool IsDark { get; private set; }

        public static bool SystemPrefersDark()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    if (k != null) return Convert.ToInt32(k.GetValue("AppsUseLightTheme", 1)) == 0;
            }
            catch { }
            return true;
        }

        /// Windows 11 22H2+ with "Transparency effects" on.
        public static bool MicaSupported()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                { int b; if (k == null || !int.TryParse(Convert.ToString(k.GetValue("CurrentBuildNumber")), out b) || b < 22621) return false; }
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    if (k != null && Convert.ToInt32(k.GetValue("EnableTransparency", 1)) == 0) return false;
                return true;
            }
            catch { return false; }
        }

        static Color C(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }
        static SolidColorBrush B(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        static Brush Radial(string inner)
        {
            var c = (Color)ColorConverter.ConvertFromString(inner);
            var b = new RadialGradientBrush(c, Color.FromArgb(0, c.R, c.G, c.B));
            b.Freeze();
            return b;
        }

        static Brush Linear(string a, string b)
        {
            var br = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(a), (Color)ColorConverter.ConvertFromString(b), new Point(0, 0), new Point(1, 1));
            br.Freeze();
            return br;
        }

        public static void Apply(ResourceDictionary r, string mode)
        {
            bool dark = mode == "dark" || (mode == "system" && SystemPrefersDark());
            IsDark = dark;
            if (dark)
            {
                r["BgBrush"] = B("#121419"); r["SideBrush"] = B("#171A21"); r["CardBrush"] = B("#1B1F27"); r["LineBrush"] = B("#333B49");
                r["TextBrush"] = B("#F2F5FA"); r["MutedBrush"] = B("#B0BBCB"); r["HoverBrush"] = B("#252B36"); r["SelectBrush"] = B("#293450"); r["NavSelBrush"] = B("#273451"); r["NavActiveBrush"] = B("#8096F2"); r["SideTextBrush"] = B("#CBD3E1"); r["AccentTextBrush"] = B("#AAB9FF");
                r["GhostBrush"] = B("#242A35"); r["TrackBrush"] = B("#333B49"); r["BoxBrush"] = B("#68758D"); r["InputBrush"] = B("#202530");
                r["ThumbBrush"] = B("#4E5A6F"); r["AltRowBrush"] = B("#20252E"); r["DialogBrush"] = B("#1B1F27"); r["OverlayBrush"] = B("#D9121419");
                r["IconTile"] = B("#2C3756"); r["HeroText"] = B("#F2F5FA"); r["HeroMuted"] = B("#B0BBCB");
                r["HeroBrush"] = B("#1B1F27"); r["RingGlow"] = B("#00000000");
                r["AuroraA"] = B("#00000000"); r["AuroraB"] = B("#00000000"); r["AuroraC"] = B("#00000000");
                r["ScrimBrush"] = B("#B80B0F1A"); r["CardHoverLine"] = B("#536180"); r["SideMica"] = B("#E6171A21"); r["EngText"] = H("#7FE3FF", "#4A93FF");
            }
            else
            {
                r["BgBrush"] = B("#F1F3F6"); r["SideBrush"] = B("#E8ECF2"); r["CardBrush"] = B("#FFFFFF"); r["LineBrush"] = B("#D4DCE7");
                r["TextBrush"] = B("#172033"); r["MutedBrush"] = B("#536077"); r["HoverBrush"] = B("#E9EDF4"); r["SelectBrush"] = B("#E2E9FA"); r["NavSelBrush"] = B("#DFE7FC"); r["NavActiveBrush"] = B("#3958CA"); r["SideTextBrush"] = B("#3C4A62"); r["AccentTextBrush"] = B("#304BB0");
                r["GhostBrush"] = B("#EDF0F5"); r["TrackBrush"] = B("#DDE3ED"); r["BoxBrush"] = B("#8997AF"); r["InputBrush"] = B("#FFFFFF");
                r["ThumbBrush"] = B("#A6B2C5"); r["AltRowBrush"] = B("#F4F6F9"); r["DialogBrush"] = B("#FFFFFF"); r["OverlayBrush"] = B("#A5172033");
                r["IconTile"] = B("#E3EAFB"); r["HeroText"] = B("#172033"); r["HeroMuted"] = B("#536077");
                r["HeroBrush"] = B("#FFFFFF"); r["RingGlow"] = B("#00000000");
                r["AuroraA"] = B("#00000000"); r["AuroraB"] = B("#00000000"); r["AuroraC"] = B("#00000000");
                r["ScrimBrush"] = B("#B8E9EDF5"); r["CardHoverLine"] = B("#A9B8D5"); r["SideMica"] = B("#E8E8ECF2"); r["EngText"] = H("#14A5D8", "#2B63E3");
            }
        }

        /// Horizontal two-stop gradient (used for big numbers).
        static Brush H(string a, string b)
        {
            var br = new LinearGradientBrush(C(a), C(b), new Point(0, 0), new Point(1, 0));
            br.Freeze();
            return br;
        }
    }

    /// The KEMAS type scale (tools/typescale.py enforces the same list at build time).
    public static class TypeScale
    {
        public const double Caption = 12.5, Body = 14, Title = 15, Section = 17, Panel = 20, Page = 26, Metric = 36;
        public static double Snap(double v)
        {
            if (v <= 13) return Caption; if (v <= 14.5) return Body; if (v <= 16) return Title; if (v <= 18.5) return Section;
            if (v <= 23) return Panel; if (v <= 30) return Page; if (v <= 40) return Metric; return v;
        }
    }

    public static class Logo
    {
        static DrawingImage cached;

        /// The KEMAS mark: gradient squircle, white K with two sweep strokes, sparkle.
        public static DrawingImage Image()
        {
            if (cached != null) return cached;
            var g = new DrawingGroup();
            var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            grad.GradientStops.Add(new GradientStop(Color.FromRgb(0x7B, 0x5C, 0xFF), 0));
            grad.GradientStops.Add(new GradientStop(Color.FromRgb(0x5A, 0x7B, 0xFF), 0.55));
            grad.GradientStops.Add(new GradientStop(Color.FromRgb(0x22, 0xD3, 0xF5), 1));
            var rect = new RectangleGeometry(new Rect(16, 16, 480, 480), 124, 124);
            g.Children.Add(new GeometryDrawing(grad, null, rect));
            var gloss = new LinearGradientBrush(Color.FromArgb(0x47, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), new Point(0, 0), new Point(0, 0.5));
            g.Children.Add(new GeometryDrawing(gloss, null, rect));
            g.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(150, 132, 60, 248), 30, 30)));
            var pen1 = new Pen(Brushes.White, 58) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var pen2 = new Pen(new SolidColorBrush(Color.FromArgb(0xD1, 255, 255, 255)), 58) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            g.Children.Add(new GeometryDrawing(null, pen1, Geometry.Parse("M 224,300 C 260,262 298,222 328,188")));
            g.Children.Add(new GeometryDrawing(null, pen2, Geometry.Parse("M 246,288 C 286,316 328,350 362,378")));
            g.Children.Add(new GeometryDrawing(Brushes.White, null, Geometry.Parse("M 382,82 Q 382,128 428,128 Q 382,128 382,174 Q 382,128 336,128 Q 382,128 382,82 Z")));
            g.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0xD9, 255, 255, 255)), null, new EllipseGeometry(new Point(434, 190), 10, 10)));
            g.Freeze();
            cached = new DrawingImage(g);
            cached.Freeze();
            return cached;
        }
    }
}
