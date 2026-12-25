using System;
using System.Collections;
using System.Collections.Generic;

namespace NeoRune
{
    /// <summary>
    /// A class of tests for "neorune test": its public methods without parameters are run as normal .NET code, outside the
    /// game, so the mod's logic (formatting, parsing, LINQ, your own structs and helpers) can be checked before playing.
    /// It's never part of the mod: the mod compiler and the editor rules leave it alone, so it can use exceptions,
    /// <see cref="ModAssert"/> and anything else from .NET.
    /// <code>
    /// [ModTests]
    /// public class FormatTests
    /// {
    ///     public void Percent() => ModAssert.Equal("12%", Stats.Percent(0.12));
    /// }
    /// </code>
    /// Code that calls the game (game classes, Log, World...) can't run there: such a test fails and says so.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class ModTestsAttribute : Attribute { }

    /// <summary>Checks for <see cref="ModTestsAttribute"/> tests: each throws <see cref="ModAssertException"/> when it fails.</summary>
    public static class ModAssert
    {
        public static void True(bool condition, string message = "expected true")
        {
            if (!condition) throw new ModAssertException(message);
        }

        public static void False(bool condition, string message = "expected false") => True(!condition, message);

        public static void Equal<T>(T expected, T actual, string? message = null)
        {
            if (EqualityComparer<T>.Default.Equals(expected, actual)) return;
            if (expected is IEnumerable e && actual is IEnumerable a && expected is not string && SameItems(e, a)) return;
            throw new ModAssertException((message != null ? message + ": " : "") + $"expected {Show(expected)}, got {Show(actual)}");
        }

        public static void NotEqual<T>(T unexpected, T actual, string? message = null)
        {
            if (EqualityComparer<T>.Default.Equals(unexpected, actual))
                throw new ModAssertException((message != null ? message + ": " : "") + $"expected anything but {Show(unexpected)}");
        }

        /// <summary>Two numbers within <paramref name="tolerance"/> of each other.</summary>
        public static void Near(double expected, double actual, double tolerance = 1e-6)
        {
            if (Math.Abs(expected - actual) > tolerance) throw new ModAssertException($"expected {expected} (±{tolerance}), got {actual}");
        }

        public static void Fail(string message) => throw new ModAssertException(message);

        static bool SameItems(IEnumerable a, IEnumerable b)
        {
            var x = a.GetEnumerator();
            var y = b.GetEnumerator();
            while (true)
            {
                bool hx = x.MoveNext(), hy = y.MoveNext();
                if (hx != hy) return false;
                if (!hx) return true;
                if (!Equals(x.Current, y.Current)) return false;
            }
        }

        static string Show(object? value) => value switch
        {
            null => "null",
            string s => $"\"{s}\"",
            IEnumerable items => "[" + string.Join(", ", Items(items)) + "]",
            _ => value.ToString() ?? "",
        };

        static IEnumerable<string> Items(IEnumerable items)
        {
            foreach (var item in items) yield return Show(item);
        }
    }

    /// <summary>A failed <see cref="ModAssert"/> check.</summary>
    public sealed class ModAssertException : Exception
    {
        public ModAssertException(string message) : base(message) { }
    }
}
