namespace TagCleaner;

internal sealed class JobProgress(Guid id) : IProgress<double>
{
    public void Report(double value) => Jobs.Update(id, null, value);
    internal void Stage(string stage, double value = 0) => Jobs.Update(id, stage, value);
}

internal static class Jobs
{
    private static readonly object Sync = new();
    private static JobState? _state;
    private static object? _result;
    private static CancellationTokenSource? _cts;

    internal static JobState? Current()
    {
        lock (Sync) return _state;
    }

    internal static JobState Start(string kind, Func<JobProgress, CancellationToken, Task<object>> work, Action<Exception>? reportError = null)
    {
        lock (Sync)
        {
            if (!Cleaner.Gate.Wait(0)) throw new InvalidOperationException("Une opération Library Quality est déjà en cours.");
            var id = Guid.NewGuid();
            var cts = new CancellationTokenSource();
            _cts = cts;
            _result = null;
            var initial = new JobState(id, kind, "running", "Préparation", 0, DateTimeOffset.UtcNow);
            _state = initial;
            _ = Task.Run(async () =>
            {
                object? value = null;
                string status = "completed", stage = "Terminé";
                string? error = null;
                try { value = await work(new JobProgress(id), cts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (cts.IsCancellationRequested)
                {
                    status = "cancelled"; stage = "Annulé";
                    error = "Opération annulée. Les éventuelles modifications sont journalisées dans les sauvegardes.";
                }
                catch (Exception ex)
                {
                    status = "failed"; stage = "Échec";
                    error = ex is InvalidOperationException or FileNotFoundException ? ex.Message : "Échec de l’opération. Consulte le journal Jellyfin et les sauvegardes.";
                    try { reportError?.Invoke(ex); } catch { }
                }
                finally
                {
                    lock (Sync)
                    {
                        _result = value;
                        _state = _state! with { Status = status, Stage = stage, Progress = status == "completed" ? 100 : _state.Progress, Error = error };
                        _cts = null;
                        cts.Dispose();
                        Cleaner.Gate.Release();
                    }
                }
            });
            return initial;
        }
    }

    internal static void Update(Guid id, string? stage, double value)
    {
        lock (Sync)
        {
            if (_state is null || _state.Id != id || _state.Status != "running" || _cts?.IsCancellationRequested == true) return;
            _state = _state with { Stage = stage ?? _state.Stage, Progress = Math.Max(_state.Progress, Math.Clamp(value, 0, 100)) };
        }
    }

    internal static JobState Cancel(Guid id)
    {
        lock (Sync)
        {
            if (_state is null || _state.Id != id) throw new FileNotFoundException("Opération introuvable.");
            if (_state.Status == "running")
            {
                _state = _state with { Stage = "Annulation demandée" };
                // CancelAsync avoids invoking callbacks while holding the state lock.
                if (_cts is not null) _ = _cts.CancelAsync();
            }
            return _state;
        }
    }

    internal static object Result(Guid id)
    {
        lock (Sync)
        {
            if (_state is null || _state.Id != id) throw new FileNotFoundException("Opération introuvable.");
            if (_state.Status != "completed" || _result is null)
                throw new InvalidOperationException("Le résultat n'est pas disponible.");
            return _result;
        }
    }
}

internal sealed class MappedProgress(IProgress<double>? target, double start, double span) : IProgress<double>
{
    public void Report(double value) => target?.Report(start + Math.Clamp(value, 0, 100) * span / 100);
}
