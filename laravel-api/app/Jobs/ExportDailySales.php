<?php

namespace App\Jobs;

use App\Models\Export;
use App\Services\SalesMath;
use Illuminate\Contracts\Queue\ShouldQueue;
use Illuminate\Foundation\Queue\Queueable;
use Illuminate\Support\Facades\Log;
use Illuminate\Support\Facades\Storage;
use Throwable;

/**
 * Builds the daily sales CSV off the request path. A redelivered job finds the export already
 * done and does nothing, so a retry after a worker crash never writes the file twice.
 */
class ExportDailySales implements ShouldQueue
{
    use Queueable;

    public int $tries = 3;

    public function __construct(public int $exportId)
    {
    }

    /** @return int[] seconds to wait before attempt 2 and attempt 3 */
    public function backoff(): array
    {
        return [5, 30];
    }

    public function handle(): void
    {
        $export = Export::find($this->exportId);

        // A request that no longer exists (rolled back, or removed) has nothing to report on, so
        // the job ends here instead of failing and being retried three times for nothing.
        if ($export === null) {
            Log::warning('Export job skipped, the export is gone', ['export_id' => $this->exportId]);

            return;
        }

        if ($export->status === Export::DONE) {
            return;
        }

        $export->update(['status' => Export::RUNNING, 'error' => null]);

        $days = SalesMath::dailySales($export->from_date->toDateString(), $export->to_date->toDateString());

        $csv = "day,sales,revenue,paid\n";
        foreach ($days as $d) {
            $csv .= sprintf("%s,%d,%s,%s\n", $d->day, $d->sales,
                number_format((float) $d->revenue, 2, '.', ''), number_format((float) $d->paid, 2, '.', ''));
        }

        $path = "exports/daily-sales-{$export->id}.csv";
        Storage::disk('local')->put($path, $csv);

        $export->update(['status' => Export::DONE, 'path' => $path, 'rows' => $days->count()]);
    }

    public function failed(Throwable $e): void
    {
        Export::whereKey($this->exportId)->update(['status' => Export::FAILED, 'error' => mb_substr($e->getMessage(), 0, 500)]);
    }
}
