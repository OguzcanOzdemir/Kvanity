using System;
using System.Drawing;

namespace Kvanity
{
    internal enum ThemeMode { Auto, Light, Dark, Midnight }

    internal sealed class Palette
    {
        public bool Dark;
        public Color Window, Card, Field, Hover, Border, Text, Muted;
        public Color Accent, AccentHover, OnAccent, AccentText, AccentSoft;
        public Color Good, Warn, Bad;
    }

    /// <summary>Which of the two apps is running. Blue sends, green receives.</summary>
    internal static class Brand
    {
        public static bool IsSender;
        public static string Name => IsSender ? "Kvanity Sender" : "Kvanity Receiver";
        public static string Version => typeof(Brand).Assembly.GetName().Version.ToString(3);
        public static Color Tile => IsSender ? Theme.Hex(0x2457E6) : Theme.Hex(0x0B7D56);
        public static readonly Color Spare = Theme.Hex(0xFFC53D);
    }

    internal static class Theme
    {
        public static Palette P { get; private set; } = new Palette();
        public static ThemeMode Mode { get; private set; }
        public static event Action Changed;

        public static Color Hex(int rgb) => Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);

        public static Color Mix(Color a, Color b, double t) => Color.FromArgb(255,
            (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

        public static void Init()
        {
            Enum.TryParse(Settings.Get("theme", "Auto"), out ThemeMode m);
            Apply(m);
            try
            {
                Microsoft.Win32.SystemEvents.UserPreferenceChanged += (s, e) => { if (Mode == ThemeMode.Auto) Apply(Mode); };
            }
            catch { }
        }

        public static void Set(ThemeMode m)
        {
            Settings.Set("theme", m);
            Apply(m);
        }

        private static void Apply(ThemeMode m)
        {
            Mode = m;
            P = Build(m == ThemeMode.Auto ? (WindowsIsDark() ? ThemeMode.Dark : ThemeMode.Light) : m);
            Changed?.Invoke();
        }

        private static bool WindowsIsDark()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
            }
            catch { return false; }
        }

        private static Palette Build(ThemeMode m)
        {
            Palette p;
            if (m == ThemeMode.Light)
                p = new Palette
                {
                    Window = Hex(0xEEF1F4), Card = Hex(0xFFFFFF), Field = Hex(0xF6F8FA), Hover = Hex(0xE9EDF1),
                    Border = Hex(0xD5DBE1), Text = Hex(0x141B22), Muted = Hex(0x566270),
                    Good = Hex(0x0B7D56), Warn = Hex(0x9A5B00), Bad = Hex(0xC0322B),
                };
            else if (m == ThemeMode.Dark)
                p = new Palette
                {
                    Dark = true,
                    Window = Hex(0x12171D), Card = Hex(0x1B222A), Field = Hex(0x141A21), Hover = Hex(0x283139),
                    Border = Hex(0x323D48), Text = Hex(0xEEF2F6), Muted = Hex(0x9DAAB7),
                    Good = Hex(0x43D39E), Warn = Hex(0xFFC53D), Bad = Hex(0xFF8178),
                };
            else
                p = new Palette
                {
                    Dark = true,
                    Window = Hex(0x000000), Card = Hex(0x0D1013), Field = Hex(0x050607), Hover = Hex(0x1C2227),
                    Border = Hex(0x262E35), Text = Hex(0xF2F5F8), Muted = Hex(0x93A0AD),
                    Good = Hex(0x43D39E), Warn = Hex(0xFFC53D), Bad = Hex(0xFF8178),
                };

            p.OnAccent = Color.White;
            if (Brand.IsSender)
            {
                p.Accent = p.Dark ? Hex(0x3566EE) : Hex(0x2457E6);
                p.AccentHover = p.Dark ? Hex(0x4A78F5) : Hex(0x1B47C4);
                p.AccentText = p.Dark ? Hex(0x8FB0FF) : Hex(0x2457E6);
            }
            else
            {
                p.Accent = p.Dark ? Hex(0x0C805A) : Hex(0x0B7D56);
                p.AccentHover = p.Dark ? Hex(0x0F8F65) : Hex(0x086644);
                p.AccentText = p.Dark ? Hex(0x43D39E) : Hex(0x0B7D56);
            }
            p.AccentSoft = Mix(p.Card, p.Accent, p.Dark ? 0.24 : 0.10);
            return p;
        }
    }
}
