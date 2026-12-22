using System;

namespace Kvanity
{
    internal static class Program
    {
        [STAThread]
        private static void Main() => Bootstrap.Run(() =>
        {
            Brand.IsSender = false;
            Settings.Load("Receiver");
            Ui.Init();
            Theme.Init();
            return new ReceiverForm();
        });
    }
}
