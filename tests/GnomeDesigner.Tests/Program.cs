namespace GnomeDesigner.Tests;

internal static partial class Program
{
    private static int Main(string[] args)
    {
        if (args.SequenceEqual(new[] { "--performance" })) return PerformanceBenchmarks.Run();
        var tests = Cases;
        var failed = 0;
        foreach (var test in tests)
        {
            try { test(); Console.WriteLine($"PASS {test.Method.Name}"); }
            catch (Exception e) { failed++; Console.Error.WriteLine($"FAIL {test.Method.Name}: {e.Message}"); }
        }
        Console.WriteLine($"{tests.Length - failed}/{tests.Length} passed");
        return failed == 0 ? 0 : 1;
    }
}
