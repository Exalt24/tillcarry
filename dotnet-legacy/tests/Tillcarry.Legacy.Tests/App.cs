using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tillcarry.Legacy;
using Tillcarry.Legacy.Data;

namespace Tillcarry.Legacy.Tests
{
    // Everything EF Core logs while a test runs: each executed SELECT (the SQLite provider also runs a PRAGMA on every connection open, which is not a query) and each warning, so a test can count queries and spot client evaluation.
    public class LogCapture : ILoggerProvider
    {
        public List<string> Commands = new List<string>();
        public List<string> Warnings = new List<string>();
        public ILogger CreateLogger(string categoryName) { return new Capture(this, categoryName); }
        public void Dispose() { }

        class Capture : ILogger
        {
            readonly LogCapture _p; readonly string _cat;
            public Capture(LogCapture p, string cat) { _p = p; _cat = cat; }
            public IDisposable BeginScope<TState>(TState state) { return null; }
            public bool IsEnabled(LogLevel l) { return true; }
            public void Log<TState>(LogLevel level, EventId id, TState state, Exception ex, Func<TState, Exception, string> fmt)
            {
                var msg = fmt(state, ex);
                if (_cat == "Microsoft.EntityFrameworkCore.Database.Command" && msg.StartsWith("Executed DbCommand") && msg.Contains("SELECT")) lock (_p) _p.Commands.Add(msg);
                else if (level == LogLevel.Warning && _cat.StartsWith("Microsoft.EntityFrameworkCore")) lock (_p) _p.Warnings.Add(msg);
            }
        }
    }

    // The real application over its own SQLite file, seeded with the same rows every time.
    public class App : WebApplicationFactory<Startup>
    {
        public readonly string DbFile = Path.Combine(Path.GetTempPath(), "tillcarry-legacy-" + Guid.NewGuid().ToString("N") + ".db");
        public readonly LogCapture Log = new LogCapture();
        public const string Secret = "test-gateway-secret";

        public App(int sales = 30)
        {
            using (var db = NewContext())
            {
                db.Database.EnsureCreated();
                Seeder.Seed(db, sales);
            }
        }

        public LegacyDbContext NewContext()
        {
            return new LegacyDbContext(new DbContextOptionsBuilder<LegacyDbContext>().UseSqlite("Data Source=" + DbFile).Options);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((ctx, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string>
            {
                { "ConnectionStrings:Till", "Data Source=" + DbFile },
                { "Gateway:Secret", Secret }
            }));
            builder.ConfigureLogging(l => { l.ClearProviders(); l.AddProvider(Log); l.SetMinimumLevel(LogLevel.Debug); });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            try { File.Delete(DbFile); } catch { }
        }
    }
}



