using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Kvanity
{
    /// <summary>Optional Windows niceties. Every call is best effort: the apps work without them.</summary>
    internal static class Native
    {
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(IntPtr h, string app, string ids);
        [DllImport("uxtheme.dll", EntryPoint = "#135")] private static extern int AllowDarkModeForApp(int mode);
        [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint flags);
        [DllImport("user32.dll")] private static extern bool FlashWindowEx(ref FlashInfo info);

        [StructLayout(LayoutKind.Sequential)]
        private struct FlashInfo { public uint Size; public IntPtr Window; public uint Flags, Count, Timeout; }

        public static void DarkTitleBar(IntPtr h, bool dark)
        {
            int v = dark ? 1 : 0;
            try
            {
                // 20 since Windows 10 2004, 19 on the builds before it (LTSC 2019 included).
                if (DwmSetWindowAttribute(h, 20, ref v, 4) != 0) DwmSetWindowAttribute(h, 19, ref v, 4);
            }
            catch { }
        }

        public static void DarkScrollBars(Control c, bool dark)
        {
            if (!c.IsHandleCreated) return;
            // Ordinal 135 only means "allow dark mode" from Windows 10 1809 on.
            try { if (Environment.OSVersion.Platform == PlatformID.Win32NT && Environment.OSVersion.Version.Build >= 17763) AllowDarkModeForApp(1); } catch { }
            try { SetWindowTheme(c.Handle, dark ? "DarkMode_Explorer" : "Explorer", null); } catch { }
        }

        /// <summary>Stops the screen from turning off in the middle of a transfer.</summary>
        public static void KeepScreenOn(bool on)
        {
            try { SetThreadExecutionState(on ? 0x80000003u : 0x80000000u); } catch { }
        }

        public static void FlashTaskbar(Form f)
        {
            try
            {
                var i = new FlashInfo { Window = f.Handle, Flags = 2 | 12, Count = 3 };
                i.Size = (uint)Marshal.SizeOf(i);
                FlashWindowEx(ref i);
            }
            catch { }
        }
    }
}
