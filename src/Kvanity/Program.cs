using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace Kvanity
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            // Bagimli DLL'ler exe'nin icine gomulu; diskte bulunmazlarsa buradan yuklenir.
            AppDomain.CurrentDomain.AssemblyResolve += ResolveEmbedded;
            Run();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Run()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => ShowError(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => ShowError(e.ExceptionObject as Exception);
            Application.Run(new MainForm());
        }

        private static void ShowError(Exception ex)
        {
            try { MessageBox.Show(ex?.ToString() ?? "Bilinmeyen hata", "Kvanity - Hata", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            catch { }
        }

        private static Assembly ResolveEmbedded(object sender, ResolveEventArgs args)
        {
            string name = new AssemblyName(args.Name).Name;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetName().Name == name) return a;

            var self = typeof(Program).Assembly;
            using (Stream s = self.GetManifestResourceStream("embedded." + name + ".dll"))
            {
                if (s == null) return null;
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
