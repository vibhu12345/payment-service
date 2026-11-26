using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Payments.Application.Diagnostics;

/// <summary>Business metrics and the activity source for traces. Exported through OpenTelemetry.</summary>
public sealed class PaymentsMetrics
{
    public const string Name = "Payments";
    public static readonly ActivitySource ActivitySource = new(Name);

    private readonly Counter<long> _processed;
    private readonly Counter<long> _replayed;
    private readonly Counter<long> _rejected;
    private readonly Histogram<double> _amount;

    public PaymentsMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(Name);
        _processed = meter.CreateCounter<long>("payments.processed", description: "Payments processed");
        _replayed = meter.CreateCounter<long>("payments.replayed", description: "Duplicate requests answered from the stored result");
        _rejected = meter.CreateCounter<long>("payments.rejected", description: "Payments rejected by a business rule");
        _amount = meter.CreateHistogram<double>("payments.amount", description: "Payment amounts");
    }

    public void Processed(string currency, decimal amount)
    {
        _processed.Add(1, new KeyValuePair<string, object?>("currency", currency));
        _amount.Record((double)amount, new KeyValuePair<string, object?>("currency", currency));
    }

    public void Replayed() => _replayed.Add(1);

    public void Rejected(string reason) =>
        _rejected.Add(1, new KeyValuePair<string, object?>("reason", reason));
}
