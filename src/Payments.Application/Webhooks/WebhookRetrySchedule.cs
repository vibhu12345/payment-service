namespace Payments.Application.Webhooks;

/// <summary>
/// When to try a failed delivery again. The delays grow, so a partner that is down for a few hours
/// still gets every event, without being flooded. (The Standard Webhooks spec suggests a similar schedule.)
/// </summary>
public static class WebhookRetrySchedule
{
    private static readonly TimeSpan[] Delays =
    [
        TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(2), TimeSpan.FromHours(5), TimeSpan.FromHours(10), TimeSpan.FromHours(10)
    ];

    /// <param name="attempts">Attempts made so far, including the one that just failed.</param>
    /// <returns>The delay before the next attempt, or null to give up.</returns>
    public static TimeSpan? NextDelay(int attempts, int maxAttempts) =>
        attempts >= maxAttempts ? null : Delays[Math.Min(attempts - 1, Delays.Length - 1)];
}
