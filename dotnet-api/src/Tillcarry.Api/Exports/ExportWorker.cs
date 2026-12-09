using System.Text;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tillcarry.Api.Data;
using Tillcarry.Api.Domain;

namespace Tillcarry.Api.Exports;

public sealed class ExportOptions
{
    public string Directory { get; set; } = "exports";

    /// <summary>Attempts before an export is marked failed.</summary>
    public int Tries { get; set; } = 3;

    /// <summary>Seconds to wait before attempt 2, then attempt 3. Empty means 5 and 30.</summary>
    public double[] BackoffSeconds { get; set; } = [];

    public TimeSpan BackoffBefore(int nextAttempt)
    {
        double[] steps = BackoffSeconds.Length > 0 ? BackoffSeconds : [5, 30];
        return TimeSpan.FromSeconds(steps[Math.Min(nextAttempt - 2, steps.Length - 1)]);
    }
}

/// <summary>The queue between the request and the worker: ids of exports waiting to be built.</summary>
public sealed class ExportQueue
{
    private readonly Channel<long> _channel = Channel.CreateUnbounded<long>();

    public void Enqueue(long exportId) => _channel.Writer.TryWrite(exportId);

    public IAsyncEnumerable<long> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}

/// <summary>
/// Builds the daily sales CSV off the request path. A redelivered job finds the export already
/// done and does nothing, so a retry never writes the file twice.
/// </summary>
public sealed class ExportProcessor(TillDbContext db, IOptions<ExportOptions> options, ILogger<ExportProcessor> log)
{
    public async Task RunAsync(long exportId, CancellationToken ct = default)
    {
        var export = await db.Exports.FindAsync([exportId], ct);

        // A request that no longer exists has nothing to report on, so the job ends instead of being retried.
        if (export is null)
        {
            log.LogWarning("Export {ExportId} skipped, it is gone", exportId);
            return;
        }

        if (export.Status == ExportStatus.Done) return;

        export.Status = ExportStatus.Running;
        export.Error = null;
        await db.SaveChangesAsync(ct);

        var days = await DailySalesQuery.RunAsync(db, export.FromDate, export.ToDate, ct);

        var csv = new StringBuilder("day,sales,revenue,paid\n");
        foreach (var d in days)
            csv.Append($"{d.Day:yyyy-MM-dd},{d.Sales},{Money.Cents(d.Revenue)},{Money.Cents(d.Paid)}\n");

        Directory.CreateDirectory(options.Value.Directory);
        var path = Path.Combine(options.Value.Directory, $"daily-sales-{export.Id}.csv");
        await File.WriteAllTextAsync(path, csv.ToString(), ct);

        export.Status = ExportStatus.Done;
        export.Path = path;
        export.Rows = days.Count;
        await db.SaveChangesAsync(ct);
    }

    public async Task FailAsync(long exportId, string message)
    {
        var text = message.Length > 500 ? message[..500] : message;
        await db.Exports.Where(e => e.Id == exportId)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.Status, ExportStatus.Failed).SetProperty(e => e.Error, text));
    }
}

/// <summary>
/// Reads export ids off the channel one at a time. On start up it also queues every export a
/// stopped process left queued or running, so a restart loses no work.
/// </summary>
public sealed class ExportWorker(
    ExportQueue queue, IServiceScopeFactory scopes, IOptions<ExportOptions> options, ILogger<ExportWorker> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using (var scope = scopes.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<TillDbContext>();
                var pending = await db.Exports
                    .Where(e => e.Status == ExportStatus.Queued || e.Status == ExportStatus.Running)
                    .OrderBy(e => e.Id).Select(e => e.Id).ToListAsync(stoppingToken);
                foreach (var id in pending) queue.Enqueue(id);
            }

            await foreach (var id in queue.ReadAllAsync(stoppingToken))
                await RunWithRetriesAsync(id, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping.
        }
    }

    private async Task RunWithRetriesAsync(long id, CancellationToken ct)
    {
        var tries = Math.Max(1, options.Value.Tries);
        Exception? last = null;

        for (var attempt = 1; attempt <= tries; attempt++)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ExportProcessor>().RunAsync(id, ct);
                return;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                last = e;
                log.LogWarning(e, "Export {ExportId} attempt {Attempt} of {Tries} failed", id, attempt, tries);
                if (attempt < tries) await Task.Delay(options.Value.BackoffBefore(attempt + 1), ct);
            }
        }

        await using var failScope = scopes.CreateAsyncScope();
        await failScope.ServiceProvider.GetRequiredService<ExportProcessor>().FailAsync(id, last!.Message);
    }
}
