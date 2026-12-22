using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Forms;

namespace Kvanity
{
    /// <summary>Start-up shared by both apps: loads the embedded DLLs, then opens the window.</summary>
    internal static class Bootstrap
    {
        private static readonly object LoadLock = new object();

        public static void Run(Func<Form> createWindow)
        {
            // Must be registered before any type from an embedded DLL is touched.
            AppDomain.CurrentDomain.AssemblyResolve += ResolveEmbedded;
            RunWindow(createWindow);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunWindow(Func<Form> createWindow)
        {
            // The interface is English on every PC, so numbers and dates are too.
            CultureInfo.DefaultThreadCurrentCulture = Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => ShowError(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => ShowError(e.ExceptionObject as Exception);
            Application.Run(createWindow());
        }

        private static void ShowError(Exception ex)
        {
            try { MessageBox.Show(ex?.ToString() ?? "Unknown error", "Kvanity", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            catch { }
        }

        [ThreadStatic] private static bool _inFallback;

        /// <summary>
        /// Derleme paketlerinden gelen (orn. System.Runtime.WindowsRuntime 4.0.14.0) bir .NET Framework
        /// bileseni istenen surumle bulunamazsa, Windows'ta kurulu 4.0.0.0 surumunu yukler.
        /// </summary>
        private static Assembly LoadFrameworkVersion(string fullName)
        {
            if (_inFallback) return null;
            try
            {
                var an = new AssemblyName(fullName);
                var token = an.GetPublicKeyToken();
                string t = token == null ? "" : BitConverter.ToString(token).Replace("-", "").ToLowerInvariant();
                if (t != "b77a5c561934e089" && t != "b03f5f7f11d50a3a" && t != "31bf3856ad364e35") return null;
                if (an.Version != null && an.Version == new Version(4, 0, 0, 0)) return null;
                _inFallback = true;
                an.Version = new Version(4, 0, 0, 0);
                return Assembly.Load(an);
            }
            catch { return null; }
            finally { _inFallback = false; }
        }

        private static Assembly ResolveEmbedded(object sender, ResolveEventArgs args)
        {
            lock (LoadLock) return ResolveCore(args);
        }

        private static Assembly ResolveCore(ResolveEventArgs args)
        {
            string name = new AssemblyName(args.Name).Name;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetName().Name == name) return a;

            var self = typeof(Bootstrap).Assembly;
            using (Stream s = self.GetManifestResourceStream("embedded." + name + ".dll"))
            {
                if (s == null) return LoadFrameworkVersion(args.Name);
                var bytes = new byte[s.Length];
                int read = 0;
                while (read < bytes.Length)
                {
                    int n = s.Read(bytes, read, bytes.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
                return Assembly.Load(bytes);
            }
        }
    }
}
