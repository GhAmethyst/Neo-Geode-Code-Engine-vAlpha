using System;
using System.Text.RegularExpressions;

namespace GeodeStandardLibrary
{
    internal static class Program
    {
        private static void Main()
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            if (GeodeStandardLibrary.TryInvoke("help", Array.Empty<object>(), out object help))
                Console.WriteLine(help);

            Console.WriteLine();
            Console.WriteLine("Entrez help(nom) pour l’aide détaillée ou exit pour quitter.");
            while (true)
            {
                Console.Write("Geode Standard Library> ");
                string? input = Console.ReadLine();
                if (input == null || input.Trim().Equals("exit", StringComparison.OrdinalIgnoreCase))
                    return;

                string command = input.Trim();
                if (command.Equals("help()", StringComparison.OrdinalIgnoreCase))
                {
                    if (GeodeStandardLibrary.TryInvoke("help", Array.Empty<object>(), out help))
                        Console.WriteLine(help);
                    continue;
                }

                Match readCommand = Regex.Match(command, @"^read\s*\((.*)\)$", RegexOptions.IgnoreCase);
                if (readCommand.Success)
                {
                    string prompt = readCommand.Groups[1].Value.Trim().Trim('"', '\'');
                    Console.Write(prompt);
                    string? enteredText = Console.ReadLine();
                    if (enteredText == null) return;
                    Console.WriteLine(enteredText);
                    continue;
                }

                if (command.StartsWith("help(", StringComparison.OrdinalIgnoreCase) && command.EndsWith(")", StringComparison.Ordinal))
                {
                    string function = command.Substring(5, command.Length - 6).Trim().Trim('"', '\'');
                    try
                    {
                        if (GeodeStandardLibrary.TryInvoke("help", new object[] { function }, out object details))
                            Console.WriteLine(details);
                    }
                    catch (FormatException ex)
                    {
                        Console.WriteLine(ex.Message);
                    }
                    continue;
                }

                Console.WriteLine("Commande inconnue. Utilisez help() ou help(fonction).");
            }
        }
    }
}
