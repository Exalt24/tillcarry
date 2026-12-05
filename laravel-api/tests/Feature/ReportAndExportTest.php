<?php

namespace Tests\Feature;

use App\Jobs\ExportDailySales;
use App\Models\Export;
use App\Models\OsposSale;
use App\Models\User;
use Illuminate\Support\Facades\Artisan;
use Illuminate\Support\Facades\DB;
use Illuminate\Support\Facades\Queue;
use Illuminate\Support\Facades\Storage;
use RuntimeException;
use Tests\TestCase;

class ReportAndExportTest extends TestCase
{
    /** The expected report, built row by row in PHP from the raw tables instead of by the SQL under test. */
    private function expectedDays(string $from, string $to): array
    {
        $sales = DB::table('ospos.ospos_sales')->where('sale_status', OsposSale::COMPLETED)
            ->where('sale_time', '>=', $from)->where('sale_time', '<', date('Y-m-d', strtotime("$to +1 day")))->get();

        $out = [];
        foreach ($sales as $s) {
            $day = substr((string) $s->sale_time, 0, 10);
            $revenue = DB::table('ospos.ospos_sales_items')->where('sale_id', $s->sale_id)->get()
                ->sum(fn ($l) => $this->lineCents($l));
            $paid = DB::table('ospos.ospos_sales_payments')->where('sale_id', $s->sale_id)->get()
                ->sum(fn ($p) => (int) round(((float) $p->payment_amount - (float) $p->cash_refund) * 100));
            $out[$day] ??= ['sales' => 0, 'revenue' => 0, 'paid' => 0];
            $out[$day]['sales']++;
            $out[$day]['revenue'] += $revenue;
            $out[$day]['paid'] += $paid;
        }
        ksort($out);

        return $out;
    }

    public function test_the_daily_report_matches_a_row_by_row_recount(): void
    {
        $this->actingAsRole(User::MANAGER);
        [$from, $to] = $this->windowEndingAtLastSale(90);

        $days = $this->getJson("/api/reports/daily-sales?from=$from&to=$to")->assertOk()->json('days');
        $expected = $this->expectedDays($from, $to);

        $this->assertNotEmpty($expected);
        $this->assertSame(array_keys($expected), array_column($days, 'day'));
        foreach ($days as $d) {
            $e = $expected[$d['day']];
            $this->assertSame($e['sales'], $d['sales'], $d['day']);
            $this->assertSame(number_format($e['revenue'] / 100, 2, '.', ''), $d['revenue'], $d['day']);
            $this->assertSame(number_format($e['paid'] / 100, 2, '.', ''), $d['paid'], $d['day']);
        }
    }

    public function test_an_empty_window_and_bad_dates(): void
    {
        $this->actingAsRole(User::MANAGER);

        $this->getJson('/api/reports/daily-sales?from=2999-01-01&to=2999-01-31')->assertOk()->assertJsonCount(0, 'days');
        $this->getJson('/api/reports/daily-sales?from=2025-02-01&to=2025-01-01')->assertStatus(422);
        $this->getJson('/api/reports/daily-sales?from=yesterday&to=today')->assertStatus(422);
        $this->getJson('/api/reports/daily-sales')->assertStatus(422);
    }

    public function test_an_export_request_queues_one_job_and_answers_202(): void
    {
        Queue::fake();
        $this->actingAsRole(User::MANAGER);
        [$from, $to] = $this->windowEndingAtLastSale();

        $res = $this->postJson('/api/exports', ['from' => $from, 'to' => $to])->assertStatus(202);

        $this->assertSame('queued', $res->json('status'));
        Queue::assertPushed(ExportDailySales::class, 1);
        Queue::assertPushed(ExportDailySales::class, fn ($j) => $j->exportId === $res->json('id'));
    }

    public function test_an_export_over_a_year_is_refused_and_queues_nothing(): void
    {
        Queue::fake();
        $this->actingAsRole(User::MANAGER);

        $this->postJson('/api/exports', ['from' => '2020-01-01', 'to' => '2022-01-01'])->assertStatus(422);
        Queue::assertNothingPushed();
    }

    public function test_the_job_writes_the_report_as_csv_and_a_redelivery_does_not_rewrite_it(): void
    {
        Storage::fake('local');
        $user = $this->userWithRole(User::MANAGER);
        [$from, $to] = $this->windowEndingAtLastSale();
        $export = Export::create(['user_id' => $user->id, 'from_date' => $from, 'to_date' => $to]);

        (new ExportDailySales($export->id))->handle();

        $export->refresh();
        $this->assertSame(Export::DONE, $export->status);
        $lines = explode("\n", trim(Storage::disk('local')->get($export->path)));
        $this->assertSame('day,sales,revenue,paid', $lines[0]);
        $this->assertCount(count($this->expectedDays($from, $to)), array_slice($lines, 1));
        $this->assertSame($export->rows, count($lines) - 1);

        Storage::disk('local')->put($export->path, 'SENTINEL');
        (new ExportDailySales($export->id))->handle();
        $this->assertSame('SENTINEL', Storage::disk('local')->get($export->path));
    }

    public function test_a_job_for_an_export_that_no_longer_exists_ends_quietly(): void
    {
        (new ExportDailySales(999999999))->handle();

        $this->assertSame(0, Export::query()->where('id', 999999999)->count());
    }

    public function test_a_job_that_gives_up_marks_the_export_failed_with_the_reason(): void
    {
        $user = $this->userWithRole(User::MANAGER);
        $export = Export::create(['user_id' => $user->id, 'from_date' => '2025-01-01', 'to_date' => '2025-01-02']);

        (new ExportDailySales($export->id))->failed(new RuntimeException('disk full'));

        $export->refresh();
        $this->assertSame(Export::FAILED, $export->status);
        $this->assertSame('disk full', $export->error);
    }

    public function test_a_job_really_travels_through_redis_and_a_worker_runs_it(): void
    {
        Storage::fake('local');
        $user = $this->userWithRole(User::MANAGER);
        [$from, $to] = $this->windowEndingAtLastSale();
        $export = Export::create(['user_id' => $user->id, 'from_date' => $from, 'to_date' => $to]);

        $queue = 'phpunit-'.bin2hex(random_bytes(4));
        ExportDailySales::dispatch($export->id)->onConnection('redis')->onQueue($queue);
        $this->assertSame(1, Queue::connection('redis')->size($queue));

        Artisan::call('queue:work', ['connection' => 'redis', '--queue' => $queue, '--stop-when-empty' => true]);

        $this->assertSame(0, Queue::connection('redis')->size($queue));
        $this->assertSame(Export::DONE, $export->refresh()->status);
    }
}
