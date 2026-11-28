using System;
using System.Collections.Generic;

namespace GeodeStandardLibrary
{
    public static class GeodeStandardLibrary
    {
        private const string Author = "Nohlan";
        private const string Copyright = "Copyright (c) 2026 Nohlan";
        private const string License = "MIT License";

        public static string GetWelcomeMessage()
        {
            return $"Geode Standard Library | {Copyright} | Auteur : {Author} | Licence : {License}";
        }

        public static bool TryInvoke(string name, IReadOnlyList<object> arguments, out object result)
        {
            result = 0m;
            if (!IsBuiltIn(name)) return false;

            try
            {
                result = name switch
                {
                    "abs" => Math.Abs(NumberArgument(name, arguments, 0, 1)),
                    "sqrt" => SquareRoot(NumberArgument(name, arguments, 0, 1)),
                    "floor" => Math.Floor(NumberArgument(name, arguments, 0, 1)),
                    "ceil" => Math.Ceiling(NumberArgument(name, arguments, 0, 1)),
                    "round" => Round(arguments),
                    "min" => Extremum(arguments, findMaximum: false),
                    "max" => Extremum(arguments, findMaximum: true),
                    "pow" => Power(arguments),
                    "sin" => UnaryDoubleFunction(name, arguments, Math.Sin),
                    "cos" => UnaryDoubleFunction(name, arguments, Math.Cos),
                    "tan" => UnaryDoubleFunction(name, arguments, Math.Tan),
                    "log" => Logarithm(arguments),
                    "exp" => UnaryDoubleFunction(name, arguments, Math.Exp),
                    "help" => Help(arguments),
                    _ => throw new FormatException($"Fonction de bibliothèque '{name}' inconnue.")
                };
                return true;
            }
            catch (OverflowException)
            {
                throw new FormatException($"Le résultat de '{name}' dépasse les limites numériques.");
            }
        }

        public static bool TryGetConstant(string name, out object value)
        {
            switch (name.ToLowerInvariant())
            {
                case "pi": value = (decimal)Math.PI; return true;
                case "e": value = (decimal)Math.E; return true;
                case "tau": value = (decimal)(2 * Math.PI); return true;
                case "phi": value = (decimal)((1 + Math.Sqrt(5)) / 2); return true;
                case "nan": value = double.NaN; return true;
                default: value = 0m; return false;
            }
        }

        private static bool IsBuiltIn(string name)
        {
            return name is "abs" or "sqrt" or "floor" or "ceil" or "round" or "min" or "max" or "pow" or "sin" or "cos" or "tan" or "log" or "exp" or "help";
        }

        private static string Help(IReadOnlyList<object> arguments)
        {
            if (arguments.Count > 1 || arguments.Count == 1 && arguments[0] is not string)
                throw new FormatException("help accepte zéro argument ou le nom d’une fonction, par exemple help(sqrt).");

            if (arguments.Count == 0)
                return $"{GetWelcomeMessage()}{Environment.NewLine}Fonctions :{Environment.NewLine}" +
                    "abs(x) : valeur absolue ; sqrt(x) : racine carrée ; floor(x) / ceil(x) : arrondi inférieur / supérieur." +
                    $"{Environment.NewLine}round(x[, decimales]) : arrondi ; min(x, ...) / max(x, ...) : extrêmes ; pow(base, exposant) : puissance." +
                    $"{Environment.NewLine}sin(x) / cos(x) / tan(x) : trigonométrie en radians ; log(x[, base]) : logarithme ; exp(x) : exponentielle." +
                    $"{Environment.NewLine}Constantes : pi (π), e (Euler), tau (2π), phi (nombre d’or), nan (Not a Number)." +
                    $"{Environment.NewLine}Instructions : str/int/dec/bool, affectation, if/elif/else, loop, func/return." +
                    $"{Environment.NewLine}Console : write(valeur) affiche une valeur ; read([invite]) affiche l’invite puis lit une chaîne saisie par l’utilisateur." +
                    $"{Environment.NewLine}Démarrage : Start.Sol(OS) compile une solution Windows." +
                    $"{Environment.NewLine}Modules : Module.nom.gem importe un module .gem. Les fichiers .kr utilisent les mêmes instructions et fonctions que les solutions .ge, sauf Start.Sol, et s’ouvrent dans le navigateur par défaut." +
                    $"{Environment.NewLine}help() affiche cette liste ; help(nom) affiche l’aide détaillée d’une fonction, constante ou instruction.";

            string function = ((string)arguments[0]).ToLowerInvariant();
            string description = function switch
            {
                "abs" => "abs(x) : valeur absolue d’un nombre.",
                "sqrt" => "sqrt(x) : racine carrée d’un nombre positif ou nul.",
                "floor" => "floor(x) : arrondit vers l’entier inférieur.",
                "ceil" => "ceil(x) : arrondit vers l’entier supérieur.",
                "round" => "round(x[, decimales]) : arrondit à 0-28 décimales.",
                "min" => "min(x, ...) : plus petite valeur parmi un ou plusieurs nombres.",
                "max" => "max(x, ...) : plus grande valeur parmi un ou plusieurs nombres.",
                "pow" => "pow(base, exposant) : élève une base à une puissance.",
                "sin" => "sin(x) : sinus de x en radians.",
                "cos" => "cos(x) : cosinus de x en radians.",
                "tan" => "tan(x) : tangente de x en radians.",
                "log" => "log(x[, base]) : logarithme naturel ou logarithme dans la base fournie.",
                "exp" => "exp(x) : exponentielle e puissance x.",
                "help" => "help() liste toutes les fonctions et constantes ; help(nom) affiche l’aide détaillée d’une fonction ou constante.",
                "pi" => "pi : constante mathématique π (3.141592653589793...).",
                "e" => "e : constante d’Euler (2.718281828459045...).",
                "tau" => "tau : constante τ, égale à 2π (6.283185307179586...).",
                "phi" => "phi : nombre d’or (1 + √5) / 2 (1.618033988749895...).",
                "nan" => "nan : valeur IEEE 754 « Not a Number », utilisée pour représenter un résultat numérique indéfini.",
                "str" => "str nom = expression : déclare une variable texte. Les autres types de variable sont int (entier), dec (nombre décimal) et bool (booléen).",
                "int" => "int nom = expression : déclare une variable entière. Les types disponibles sont str, int, dec et bool.",
                "dec" => "dec nom = expression : déclare une variable décimale. Les types disponibles sont str, int, dec et bool.",
                "bool" => "bool nom = expression : déclare une variable booléenne (true ou false). Les types disponibles sont str, int, dec et bool.",
                "if" => "if (condition) { ... } : exécute un bloc si la condition est vraie. Utilisez elif (condition) et else pour les autres cas.",
                "elif" => "elif (condition) { ... } : ajoute une condition alternative après if ou un autre elif.",
                "else" => "else { ... } : bloc de repli après if/elif lorsque aucune condition précédente n’est vraie.",
                "loop" => "loop (condition) { ... } : répète le bloc tant que la condition reste vraie.",
                "func" => "func nom(param1, param2) { ... } : déclare une fonction. Utilisez return expression pour renvoyer une valeur.",
                "return" => "return expression : termine une fonction et renvoie une valeur. return sans valeur renvoie une chaîne vide.",
                "write" => "write(expression) : évalue et affiche la valeur dans la console de l’IDE.",
                "read" => "read([invite]) : affiche l’invite facultative, ouvre une saisie utilisateur et renvoie la chaîne entrée. Exemple : str nom = read(\"Ton nom ?\"). Annuler interrompt l’exécution.",
                "start.sol" => "Start.Sol(\"Windows\") : compile et lance la solution pour l’OS cible. Cette version prend uniquement Windows en charge.",
                "module" => "Module.nom.gem : importe le fichier nom.gem situé à côté de la solution .ge, puis ses fonctions s’appellent avec nom.fonction(...).",
                _ => throw new FormatException($"Aucune aide disponible pour '{function}'. Utilisez help() pour la liste des fonctions et instructions.")
            };
            return $"{description}{Environment.NewLine}{Copyright} | Auteur : {Author} | Licence : {License}";
        }

        private static decimal UnaryDoubleFunction(string name, IReadOnlyList<object> arguments, Func<double, double> operation)
        {
            decimal value = NumberArgument(name, arguments, 0, 1);
            return (decimal)operation((double)value);
        }

        private static decimal Logarithm(IReadOnlyList<object> arguments)
        {
            if (arguments.Count is < 1 or > 2)
                throw new FormatException("La fonction 'log' attend un nombre positif et une base facultative.");

            decimal value = NumberArgument("log", arguments, 0, arguments.Count);
            if (value <= 0) throw new FormatException("La fonction 'log' exige un nombre strictement positif.");
            double logarithm = arguments.Count == 1
                ? Math.Log((double)value)
                : CalculateLogarithmWithBase(value, arguments[1]);
            return (decimal)logarithm;
        }

        private static double CalculateLogarithmWithBase(decimal value, object baseValue)
        {
            decimal numberBase = baseValue is decimal decimalBase
                ? decimalBase
                : baseValue is int integerBase
                    ? integerBase
                    : throw new FormatException("La base de 'log' doit être numérique.");
            if (numberBase <= 0 || numberBase == 1)
                throw new FormatException("La base de 'log' doit être positive et différente de 1.");
            return Math.Log((double)value, (double)numberBase);
        }

        private static decimal NumberArgument(string name, IReadOnlyList<object> arguments, int index, int expectedCount)
        {
            RequireCount(name, arguments, expectedCount);
            if (arguments[index] is decimal number) return number;
            if (arguments[index] is int integer) return integer;
            throw new FormatException($"La fonction '{name}' attend des nombres.");
        }

        private static decimal SquareRoot(decimal value)
        {
            if (value < 0) throw new FormatException("La racine carrée exige un nombre positif ou nul.");
            return (decimal)Math.Sqrt((double)value);
        }

        private static decimal Round(IReadOnlyList<object> arguments)
        {
            if (arguments.Count is < 1 or > 2)
                throw new FormatException("La fonction 'round' attend un nombre et un nombre de décimales facultatif.");

            decimal value = NumberArgument("round", arguments, 0, arguments.Count);
            int digits = 0;
            if (arguments.Count == 2)
            {
                if (arguments[1] is not decimal places || places != decimal.Truncate(places) || places < 0 || places > 28)
                    throw new FormatException("Le nombre de décimales de 'round' doit être un entier entre 0 et 28.");
                digits = (int)places;
            }
            return Math.Round(value, digits, MidpointRounding.ToEven);
        }

        private static decimal Extremum(IReadOnlyList<object> arguments, bool findMaximum)
        {
            if (arguments.Count == 0)
                throw new FormatException($"La fonction '{(findMaximum ? "max" : "min")}' attend au moins un nombre.");

            decimal result = NumberArgument(findMaximum ? "max" : "min", arguments, 0, arguments.Count);
            for (int i = 1; i < arguments.Count; i++)
            {
                decimal value = NumberArgument(findMaximum ? "max" : "min", arguments, i, arguments.Count);
                result = findMaximum ? Math.Max(result, value) : Math.Min(result, value);
            }
            return result;
        }

        private static decimal Power(IReadOnlyList<object> arguments)
        {
            if (arguments.Count != 2)
                throw new FormatException("La fonction 'pow' attend exactement deux nombres.");

            decimal basis = NumberArgument("pow", arguments, 0, 2);
            decimal exponent = NumberArgument("pow", arguments, 1, 2);
            double value = Math.Pow((double)basis, (double)exponent);
            if (double.IsNaN(value) || double.IsInfinity(value) || value > (double)decimal.MaxValue || value < (double)decimal.MinValue)
                throw new FormatException("Le résultat de 'pow' dépasse les limites numériques.");
            return (decimal)value;
        }

        private static void RequireCount(string name, IReadOnlyList<object> arguments, int expectedCount)
        {
            if (arguments.Count != expectedCount)
                throw new FormatException($"La fonction '{name}' attend {expectedCount} paramètre(s), mais {arguments.Count} reçu(s).");
        }
    }
}

