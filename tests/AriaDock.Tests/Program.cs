using System;
using System.Collections.Generic;
using System.Text;

namespace AriaDock.Tests {
    static class Program {
        static int Main(string[] args) {
            string filter = args.Length > 0 ? args[0] : null;
            var tests = new List<KeyValuePair<string, Action>>();
            CoreTests.Register(tests);

            int run = 0, failed = 0;
            var failures = new List<string>();
            foreach (var test in tests) {
                if (filter != null && test.Key.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                run++;
                try {
                    test.Value();
                    Console.WriteLine("  ok    " + test.Key);
                } catch (Exception ex) {
                    failed++;
                    failures.Add(test.Key);
                    Console.WriteLine("  FAIL  " + test.Key);
                    foreach (string line in ex.Message.Replace("\r", "").Split('\n'))
                        Console.WriteLine("        " + line);
                }
            }
            Console.WriteLine();
            if (failed == 0) {
                Console.WriteLine("PASS  " + run + " tests");
                return 0;
            }
            Console.WriteLine("FAIL  " + failed + " of " + run + " tests");
            foreach (string name in failures) Console.WriteLine("  - " + name);
            return 1;
        }
    }

    static class Check {
        public static void Equal<T>(T expected, T actual, string message = null) {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new Exception((message == null ? "" : message + ": ") +
                    "expected <" + Show(expected) + "> but was <" + Show(actual) + ">");
        }

        public static void NotEqual<T>(T unexpected, T actual, string message = null) {
            if (EqualityComparer<T>.Default.Equals(unexpected, actual))
                throw new Exception((message == null ? "" : message + ": ") + "did not expect <" + Show(actual) + ">");
        }

        public static void True(bool condition, string message) {
            if (!condition) throw new Exception(message);
        }

        public static void False(bool condition, string message) {
            if (condition) throw new Exception(message);
        }

        public static void Null(object value, string message) {
            if (value != null) throw new Exception(message + ": expected null but was <" + Show(value) + ">");
        }

        public static void NotNull(object value, string message) {
            if (value == null) throw new Exception(message + ": expected a value but was null");
        }

        public static void Contains(string text, string expected, string message) {
            if (text == null || text.IndexOf(expected, StringComparison.Ordinal) < 0)
                throw new Exception(message + ": expected to find <" + expected + "> in <" + Show(text) + ">");
        }

        public static void Sequence(int[] expected, int[] actual, string message) {
            if (expected == null || actual == null || expected.Length != actual.Length)
                throw new Exception(message + ": sequence length differs, expected <" + Join(expected) +
                    "> but was <" + Join(actual) + ">");
            for (int i = 0; i < expected.Length; i++) {
                if (expected[i] != actual[i])
                    throw new Exception(message + ": index " + i + " expected " + expected[i] +
                        " but was " + actual[i] + " (expected <" + Join(expected) + ">, actual <" + Join(actual) + ">)");
            }
        }

        static string Join(int[] values) {
            if (values == null) return "null";
            var text = new StringBuilder();
            foreach (int value in values) {
                if (text.Length > 0) text.Append(',');
                text.Append(value);
            }
            return text.ToString();
        }

        public static void DoesNotContain(string text, string unexpected, string message) {
            if (text != null && text.IndexOf(unexpected, StringComparison.OrdinalIgnoreCase) >= 0)
                throw new Exception(message + ": did not expect <" + unexpected + "> in <" + Show(text) + ">");
        }

        static string Show(object value) {
            if (value == null) return "null";
            return value.ToString().Replace("\r", "\\r").Replace("\n", "\\n");
        }
    }
}
