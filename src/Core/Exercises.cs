using Companion.Protocol;
using Companion.Updater;

namespace Companion.Releases;

public enum Scenario { Desktop, Service, Backup, Login, Setup, Workstation, Disconnect }
public sealed record ExerciseResult(string Directory, Receipt Receipt);

public sealed class Exercises(string parent)
{
    public ExerciseResult Start(Scenario scenario)
    {
        Practice.RequireLocal(parent);
        Directory.CreateDirectory(parent);
        var dir = Practice.Create(Path.Combine(parent, Guid.NewGuid().ToString("N")), scenario != Scenario.Desktop);
        var job = new Coordinator(dir, checkpoint: at =>
        {
            if (scenario == Scenario.Disconnect && at == "ServiceWritten")
                throw new OperationCanceledException("Simulated interruption after the service write.");
        });
        try
        {
            var fault = scenario switch
            {
                Scenario.Backup => Fault.Backup,
                Scenario.Login => Fault.Login,
                Scenario.Setup => Fault.Setup,
                Scenario.Workstation => Fault.Workstation,
                _ => Fault.None
            };
            return new(dir, job.Run(fault));
        }
        catch (OperationCanceledException) when (scenario == Scenario.Disconnect)
        {
            return new(dir, job.Status());
        }
    }

    public ExerciseResult Reconcile(string folder)
    {
        var child = new DirectoryInfo(folder);
        Wire.Require(child.Parent?.FullName == Path.GetFullPath(parent)
            && Guid.TryParseExact(child.Name, "N", out _), "Select a known local practice operation.");
        return new(folder, new Coordinator(folder).Run(reconcile: true));
    }

    public IEnumerable<ExerciseResult> History(Action<string>? warning = null)
    {
        if (!Directory.Exists(parent)) yield break;
        foreach (var folder in Directory.EnumerateDirectories(parent))
        {
            if (!Guid.TryParseExact(Path.GetFileName(folder), "N", out _)) continue;
            ExerciseResult? result;
            try
            {
                Practice.RequireLocal(folder);
                result = new(folder, new Coordinator(folder).Status());
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                warning?.Invoke(Path.GetFileName(folder)[..8] + " · " + error.Message);
                continue;
            }
            yield return result;
        }
    }
}
