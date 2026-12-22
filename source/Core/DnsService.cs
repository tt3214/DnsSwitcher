using System;
using System.Collections.Generic;

namespace DnsSwitcher.Core
{
    /// <summary>Runs one command. Implemented with real processes in Sys; faked in tests.</summary>
    public interface ICommandRunner
    {
        /// <summary>Returns the exit code, or -1 if it could not be started or timed out.</summary>
        int Run(CommandStep step);
    }

    public sealed class ApplyResult
    {
        public bool Success { get; set; }
        public string FailedStep { get; set; }
        public int ExitCode { get; set; }
        public bool CacheCleared { get; set; }
    }

    /// <summary>Changes DNS settings. The real one needs administrator rights; tests use a fake.</summary>
    public interface IDnsApplier
    {
        ApplyResult Apply(int ifIndex, DnsRequest request);
    }

    public interface IBackupStore
    {
        void Save(Backup backup);
        Backup Load(string adapterId);
        bool Exists(string adapterId);
        void Delete(string adapterId);
    }

    /// <summary>Applies by running netsh (then flushing the DNS cache) through an <see cref="ICommandRunner"/>.</summary>
    public sealed class NetshDnsApplier : IDnsApplier
    {
        private readonly ICommandRunner _runner;
        public NetshDnsApplier(ICommandRunner runner) { _runner = runner; }

        public ApplyResult Apply(int ifIndex, DnsRequest request)
        {
            var result = new ApplyResult { Success = true };
            foreach (var step in DnsPlanner.Plan(ifIndex, request))
            {
                var code = _runner.Run(step);
                if (code != 0)
                {
                    result.Success = false; result.FailedStep = step.Description; result.ExitCode = code;
                    return result;
                }
            }
            result.CacheCleared = _runner.Run(DnsPlanner.FlushStep()) == 0;
            return result;
        }
    }

    public enum ServiceStatus { Success, Failed, NoBackup }

    public sealed class ServiceOutcome
    {
        public ServiceStatus Status { get; set; }
        public bool RolledBack { get; set; }
        public bool Verified { get; set; }
        public bool CacheCleared { get; set; }
        public string FailedStep { get; set; }
        public int ExitCode { get; set; }
    }

    /// <summary>The apply / undo workflow: back up, apply, roll back on failure, verify.</summary>
    public sealed class DnsService
    {
        private readonly IDnsApplier _applier;
        private readonly IBackupStore _store;
        private readonly Func<string, AdapterInfo> _reread;

        public DnsService(IDnsApplier applier, IBackupStore store, Func<string, AdapterInfo> reread)
        { _applier = applier; _store = store; _reread = reread; }

        public ServiceOutcome Apply(AdapterInfo before, DnsRequest request)
        {
            // Remember the previous settings (only when something will actually change and they were read reliably).
            if (before.Known && !request.IsAlreadyApplied(before)) _store.Save(Backup.From(before));
            var result = _applier.Apply(before.Index, request);
            if (!result.Success)
            {
                var rolled = false;
                if (before.Known)
                    rolled = _applier.Apply(before.Index, Backup.From(before).ToRequest()).Success;
                return new ServiceOutcome { Status = ServiceStatus.Failed, RolledBack = rolled, FailedStep = result.FailedStep, ExitCode = result.ExitCode };
            }
            return new ServiceOutcome { Status = ServiceStatus.Success, CacheCleared = result.CacheCleared, Verified = Verify(before.Id, request) };
        }

        public ServiceOutcome Undo(AdapterInfo before)
        {
            var backup = _store.Load(before.Id);
            if (backup == null) return new ServiceOutcome { Status = ServiceStatus.NoBackup };
            var request = backup.ToRequest();
            if (!before.HasIPv6) request.V6 = null;
            var result = _applier.Apply(before.Index, request);
            if (!result.Success)
                return new ServiceOutcome { Status = ServiceStatus.Failed, FailedStep = result.FailedStep, ExitCode = result.ExitCode };
            var verified = Verify(before.Id, request);
            if (verified) _store.Delete(before.Id);
            return new ServiceOutcome { Status = ServiceStatus.Success, CacheCleared = result.CacheCleared, Verified = verified };
        }

        private bool Verify(string id, DnsRequest request)
        {
            var after = _reread(id);
            return after != null && request.IsAlreadyApplied(after);
        }
    }
}
