using System;
using System.IO;
using System.Threading;
using Avalonia.Controls;
using AiPulse;
using Microsoft.Data.Sqlite;
using Xunit;

public class HistoryReadTests
{
    [Fact]
    public void HistoryReadsCommittedWalDataWhileAnotherConnectionWrites()
    {
        string folder = Path.Combine(Path.GetTempPath(), "aipulse-history-test-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "pulse.db");
        long end = J.Now / 60 * 60;
        try
        {
            using var store = new Storage(path, 90);
            store.Sample(end - 60, [new("gpu.engine", "GPU", "Fixture", "%", 20, "test")]);
            store.Sample(end - 91 * 86400, [new("gpu.engine", "GPU", "Fixture", "%", 42, "test")]);
            using var writer = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
            writer.Open();
            using var transaction = writer.BeginTransaction();
            using var command = writer.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "UPDATE minute_metrics SET total=80,minimum=80,maximum=80";
            command.ExecuteNonQuery();

            var series = new MetricHistoryLine("GPU", "gpu.load", "#40d5ed", "gpu.engine");
            var points = store.ReadMetricHistory(end - 86400, end, [series], CancellationToken.None);
            Assert.Equal(20, Assert.Single(Assert.Single(points).Points).Average);

            string backup = store.Backup(Path.Combine(folder, "backups"));
            string restorePath = Path.Combine(folder, "restored.db");
            Storage.MaterializeBackup(backup, restorePath);
            using var restored = new Storage(restorePath);
            var restoredPoints = restored.ReadMetricHistory(end - 100 * 86400, end, [series], CancellationToken.None);
            Assert.Equal(20, Assert.Single(Assert.Single(restoredPoints).Points).Average);

            transaction.Commit();
            points = store.ReadMetricHistory(end - 86400, end, [series], CancellationToken.None);
            Assert.Equal(80, Assert.Single(Assert.Single(points).Points).Average);
            Assert.ThrowsAny<OperationCanceledException>(() =>
                store.ReadMetricHistory(end - 86400, end, [series], new CancellationToken(true)));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void RefreshKeepsTheChartRangeControlAndUpdatesItsAction()
    {
        var host = new ContentControl();
        int applied = 0;
        var picker = new MainWindow.ChartRangeDropdown("GPU range", [new(900, "15 min"), new(3600, "1 hour")], 900, _ => applied = -1);
        var originalItems = picker.ItemsSource;
        Reconciler.Show(host, picker);

        Reconciler.Show(host, new MainWindow.ChartRangeDropdown("GPU range", [new(900, "15 min"), new(3600, "1 hour")], 900, seconds => applied = seconds));

        Assert.Same(picker, host.Content);
        Assert.Same(originalItems, picker.ItemsSource);
        picker.SelectedIndex = 1;
        Assert.Equal(3600, applied);
    }
}
