using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Kestrel.Bank.Runtime;

/// <summary>
/// The studio weaves calls to this class into every loop and method the player writes, so an endless
/// loop or runaway recursion fails one request instead of taking the whole game down.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class Guard
{
    private static readonly AsyncLocal<long> Deadline = new();
    [ThreadStatic] private static int _ticks;

    /// <summary>Starts the clock for the current request or test.</summary>
    public static void Allow(TimeSpan time) => Deadline.Value = Environment.TickCount64 + (long)time.TotalMilliseconds;

    /// <summary>Runs on every loop iteration.</summary>
    public static void Tick()
    {
        if ((++_ticks & 0x3FF) != 0) return;
        var deadline = Deadline.Value;
        if (deadline != 0 && Environment.TickCount64 > deadline)
            throw new TimeoutException("This code ran past its time limit. Look for a loop that never ends.");
    }

    /// <summary>Runs at the start of every method. Turns a stack overflow, which would kill the process, into an exception.</summary>
    public static void Enter()
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        Tick();
    }
}
