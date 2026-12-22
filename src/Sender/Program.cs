using System;

namespace Kvanity
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args) => Bootstrap.Run(() =>
        {
            Brand.IsSender = true;
            Settings.Load("Sender");
            Ui.Init();
            Theme.Init();
            return new SenderForm(args.Length > 0 ? args[0] : null);
        });
    }
}
