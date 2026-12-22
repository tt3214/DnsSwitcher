using System;
using System.Text.RegularExpressions;

namespace DnsSwitcher.Core
{
    /// <summary>
    /// Builds the Arguments string for ProcessStartInfo from an argument LIST. Only plain tokens are
    /// allowed (letters, digits and = : . , - { }), so nothing needs quoting and nothing can be injected.
    /// </summary>
    public static class CommandLine
    {
        private static readonly Regex Safe = new Regex(@"^[A-Za-z0-9=:.,/{}\-]+\z", RegexOptions.CultureInvariant);

        public static string Join(string[] args)
        {
            if (args == null || args.Length == 0) throw new ArgumentException("No arguments.");
            foreach (var a in args)
                if (a == null || !Safe.IsMatch(a)) throw new ArgumentException("Unsafe argument rejected.");
            return string.Join(" ", args);
        }
    }
}
