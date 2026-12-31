using System.Runtime.InteropServices;
namespace MeatVolumePrototype;

public sealed partial class MeatSkin
{
    // Accumulated across hides and substeps. A test can hold the game clock
    // fixed while measuring elapsed CPU time with an independent host clock.
    [DllImport("__Internal", EntryPoint = "web_solver_now")]
    private static extern double SolverNow();
    [DllImport("__Internal", EntryPoint = "web_solver_stats")]
    private static extern void SolverStats(int steps, int substeps, double total, double search,
        double contacts, double constraints, double sheet, double meat, double setup, double sweep,
        double grid, double query, double organise, double resolve, double linkVisits, double contactVisits);
    private static int skinSteps, skinSubs;
    private static double skinTotal, skinSearch, skinContacts, skinConstraints, skinSheet, skinMeat, skinSetup, skinSweep;
    private static double skinGrid, skinQuery, skinOrganise, skinResolve, skinEdges, skinPairs;
    internal static void ReportSolver() => SolverStats(skinSteps,skinSubs,skinTotal,skinSearch,
        skinContacts,skinConstraints,skinSheet,skinMeat,skinSetup,skinSweep,
        skinGrid,skinQuery,skinOrganise,skinResolve,skinEdges,skinPairs);
}
