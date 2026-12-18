namespace Hatch.Api.Tests.E2e;

/// <summary>
/// Lets one WebKit case at a time use the shared WebKit browser, on every platform (HA-3392, HA-3490).
///
/// <para>Why: on macOS, WebKit's GPU process draws into IOSurfaces - graphics buffers the kernel
/// counts across the whole machine and caps. A full run once spent the cap, the kernel logged
/// <c>IOSurface: init error - failed to alloc surface id</c>, and WindowServer aborted, which closes
/// every app the person has open. Two WebKit cases side by side double what the browser holds at its
/// peak, and the cases were only ever serial because they shared one collection, which HA-3360
/// took away. Linux has no such cap, but with the cases side by side up to four phone pages at device
/// scale 3 shared one WebKit browser, and two of them crashed on CI (HA-3490); so the gate holds there too.</para>
///
/// <para>Whether the gate holds is a parameter, so a test can run either branch on any host.</para>
/// </summary>
internal sealed class WebKitGate(bool oneAtATime)
{
    private readonly SemaphoreSlim gate = new(1, 1);

    /// <summary>
    /// Joins the queue. The lease is yours once <see cref="Lease.Held"/> completes, and
    /// <see cref="Lease.Release"/> gives it back whenever it is called: before it is held, after, or twice.
    /// </summary>
    public Lease Take() => oneAtATime ? new Lease(gate) : Lease.NotNeeded;

    internal sealed class Lease
    {
        /// <summary>A lease that is held from the start and has nothing to give back.</summary>
        public static readonly Lease NotNeeded = new(null);

        private readonly SemaphoreSlim? gate;
        private readonly CancellationTokenSource giveUp = new();
        private readonly object sync = new();
        private bool acquired;
        private bool released;

        internal Lease(SemaphoreSlim? gate)
        {
            this.gate = gate;
            Held = gate is null ? Task.CompletedTask : AcquireAsync();
        }

        /// <summary>Completes when this lease is the one in use. Never faults.</summary>
        public Task Held { get; }

        /// <summary>
        /// Gives the lease back, once however often it is called. Safe on a lease still waiting its turn -
        /// a case whose launch gave up on the wait, or threw - which leaves the queue instead of taking its
        /// turn later and never giving it back.
        /// </summary>
        public void Release()
        {
            if (gate is null) return;

            bool giveBack;
            lock (sync)
            {
                if (released) return;
                released = true;
                giveBack = acquired;
            }

            if (giveBack) gate.Release();
            else giveUp.Cancel();
        }

        private async Task AcquireAsync()
        {
            try
            {
                await gate!.WaitAsync(giveUp.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            bool giveBack;
            lock (sync)
            {
                acquired = true;
                giveBack = released;
            }

            // Released between the semaphore letting this in and here: nobody will use it.
            if (giveBack) gate.Release();
        }
    }
}
