// Three-way tessellation benchmark: local LibTessCore build vs the published
// legacy LibTessDotNet package vs Poly2Tri, all in one process over the same
// embedded shape corpus (22 shapes).
//
// Usage:
//   LibTessCore.Bench                 - full interleaved comparison (default)
//   LibTessCore.Bench local  <mode>   - one leg; modes: fresh|reuse|fresh1|reuse1
//   LibTessCore.Bench nuget  <mode>
//   LibTessCore.Bench p2t
using Bench;

if (args.Length == 0 || args[0] == "all")
{
    const int reps = 11;
    System.Console.WriteLine("=== Full suite: 22 shapes x 5 winding rules per pass ===");
    for (int round = 1; round <= 3; round++)
    {
        System.Console.WriteLine($"--- round {round} ---");
        Reporter.Settle(); NugetRunner.Run("fresh", reps);
        Reporter.Settle(); LocalRunner.Run("fresh", reps);
        Reporter.Settle(); NugetRunner.Run("reuse", reps);
        Reporter.Settle(); LocalRunner.Run("reuse", reps);
    }
    System.Console.WriteLine();
    System.Console.WriteLine("=== Single winding (EvenOdd), comparable to Poly2Tri ===");
    for (int round = 1; round <= 3; round++)
    {
        System.Console.WriteLine($"--- round {round} ---");
        Reporter.Settle(); P2TBench.Run(reps);
        Reporter.Settle(); LocalRunner.Run("fresh1", reps);
        Reporter.Settle(); LocalRunner.Run("reuse1", reps);
        Reporter.Settle(); NugetRunner.Run("fresh1", reps);
    }
}
else
{
    var leg = args[0];
    var mode = args.Length > 1 ? args[1] : "fresh";
    int reps = args.Length > 2 ? int.Parse(args[2]) : 11;
    switch (leg)
    {
        case "local": LocalRunner.Run(mode, reps); break;
        case "nuget": NugetRunner.Run(mode, reps); break;
        case "p2t": P2TBench.Run(reps); break;
        case "profile": ProfileRunner.Run(reps); break;
        case "seq":
            foreach (var leg2 in mode.Split(','))
            {
                Reporter.Settle();
                if (leg2 == "local") LocalRunner.Run("fresh", reps);
                else if (leg2 == "nuget") NugetRunner.Run("fresh", reps);
            }
            break;
        default: System.Console.WriteLine($"Unknown leg '{leg}'. Use: local | nuget | p2t | profile | seq | all"); break;
    }
}
