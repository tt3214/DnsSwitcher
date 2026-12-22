using System;
using DnsSwitcher.UI;
using WUH.Shared;

namespace DnsSwitcher
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args) => UtilityForm.RunApp("DNS Switcher", () => new MainForm(args));
    }
}
