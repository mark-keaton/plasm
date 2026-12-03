// Sends stale cards back to the backlog, when the host starts and then every
// `Kanban:StaleCardsEvery` (an hour unless configured). Which cards are stale,
// and what sending one back does, are the F# core's
// (Boards.SendStaleBackAsync, Workflows.sendStaleBack), on Boards' clock;
// this job says when. The wait between runs is the host's one clock, the
// TimeProvider in its services, which Boards was opened with.
using Plasm.CSharp;

namespace Kanban.Host;

public sealed class StaleCards(Boards kanban, TimeProvider time, IConfiguration configuration, ILogger<StaleCards> log) : BackgroundService
{
    readonly TimeSpan every = configuration.GetValue("Kanban:StaleCardsEvery", TimeSpan.FromHours(1));

    /// A run the database failed (a warning), and one the data layer's own
    /// code failed (an error), each with its own event id.
    static readonly EventId Unavailable = new(1001, "StaleCardsUnavailable");
    static readonly EventId Usage = new(1002, "StaleCardsUsage");

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(every, time);
        do
        {
            try
            {
                var sent = await kanban.SendStaleBackAsync(stopping);
                log.LogInformation("Stale cards sent back: {Cards}", sent.Cards);
            }
            catch (UnavailableException unavailable)
            {
                // The database may come back; the next run tries again.
                log.LogWarning(Unavailable, unavailable, "Sending stale cards back failed; trying again in {Every}", every);
            }
            catch (UsageException usage)
            {
                // A mistake in the data layer's code: an error, loud as a bug and
                // not as an outage. An exception out of a BackgroundService stops
                // the whole host, so the API stays up and the next run tries again.
                log.LogError(Usage, usage, "Sending stale cards back is a mistake in the data layer; trying again in {Every}", every);
            }
        }
        while (await timer.WaitForNextTickAsync(stopping));
    }
}
