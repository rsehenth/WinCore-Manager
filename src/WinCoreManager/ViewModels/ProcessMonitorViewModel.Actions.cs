using System.ComponentModel;
using System.Globalization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.ProcessMonitor;

namespace WinCoreManager.ViewModels;

public sealed partial class ProcessMonitorViewModel
{
    private ProcessOutcome? _closeVerdict, _terminateVerdict;
    private readonly IExternalNavigation _navigation;

    private bool CanOpenExecutableLocation() => Selected is { Exited: false, Sample.Path.Length: > 0 };

    [RelayCommand(CanExecute = nameof(CanOpenExecutableLocation))]
    private void OpenExecutableLocation()
    {
        if (!CanOpenExecutableLocation() || Selected?.Sample.Path is not { } path) return;
        ActionStatus = _navigation.SelectExecutable(path) ? "" : L("Action.LocationUnavailable");
    }

    public string CloseActionHelp => ActionHelp(_closeVerdict, "Action.CloseHint");
    public string TerminateActionHelp => ActionHelp(_terminateVerdict, "Action.TerminateHint");
    public string TreeActionHelp => ActionHelp(_terminateVerdict, "Action.TreeHint");

    private string ActionHelp(ProcessOutcome? verdict, string help) => verdict switch
    {
        ProcessOutcome.Ready => L(help),
        ProcessOutcome.Blocked when Selected is { } row => row.ProtectionExplanation + " " + L("Action.Policy"),
        { } outcome => L("Outcome." + outcome),
        _ => Selected is null ? L("Details.Empty") : L("Action.Checking"),
    };

    private void SetActionVerdicts(ProcessOutcome? close, ProcessOutcome? terminate)
    {
        _closeVerdict = close;
        _terminateVerdict = terminate;
        OnPropertyChanged(nameof(CloseActionHelp));
        OnPropertyChanged(nameof(TerminateActionHelp));
        OnPropertyChanged(nameof(TreeActionHelp));
    }

    private void LoadDetails(ProcessRow? row)
    {
        OpenExecutableLocationCommand.NotifyCanExecuteChanged();
        _detail?.Cancel();
        MayAct = MayClose = false;
        SetActionVerdicts(null, null);
        if (row is null)
        {
            Details = "";
            DetailHistory = [];
            _essentials.Clear();
            _advanced.Clear();
            Purpose = "";
            ActionHint = "";
            return;
        }
        var previousId = _detailsId;
        _detailsId = row.Sample.Id;
        if (previousId != _detailsId) _identity = default;
        UpdateDetails(row);
        if (!row.Exited && !row.Sample.Id.Verified)
        {
            // Windows refused even a limited query: report that denial instead of a check that never ends.
            var refused = row.Sample.Protection == ProcessProtection.Restricted ? ProcessOutcome.AccessDenied : ProcessOutcome.Blocked;
            SetActionVerdicts(refused, refused);
            UpdateDetails(row);
            return;
        }
        if (!_active || Tab != 1 || row.Exited) return;
        var detail = new CancellationTokenSource();
        _detail = detail;
        _readingDetail = ReadDetailAsync(_readingDetail, row, detail);
    }

    private async Task ReadDetailAsync(Task previous, ProcessRow row, CancellationTokenSource detail)
    {
        var token = detail.Token;
        try
        {
            await previous;
            var sample = row.Sample;
            var result = await Task.Run(() =>
            {
                using var process = ProcessNative.Open(ProcessNative.Query | ProcessNative.Synchronize, false, sample.Id.Pid);
                if (process.IsInvalid || !ProcessNative.Times(process, out var birth, out _, out _, out _) ||
                    birth != sample.Id.Created || ProcessNative.Wait(process, 0) != ProcessNative.Pending ||
                    !string.Equals(ProcessNative.ImagePath(process), sample.Path, StringComparison.OrdinalIgnoreCase))
                {
                    var outcome = process.IsInvalid ? ProcessOutcome.AccessDenied : ProcessOutcome.Changed;
                    return (null, default((string?, int?, bool?)), (outcome, outcome));
                }
                var identity = ProcessNative.Identity(process);
                var metadata = _metadata.Read(sample.Id, sample.Path, token);
                return (metadata, identity, _actions.CheckTarget(sample, token));
            }, token);
            if (token.IsCancellationRequested || Selected != row || row.Exited) return;
            row.File = result.Item1;
            row.NotifyDisplay();
            _identity = result.Item2;
            var (close, terminate) = result.Item3;
            MayAct = !Paused && terminate == ProcessOutcome.Ready;
            MayClose = !Paused && close == ProcessOutcome.Ready;
            SetActionVerdicts(close, terminate);
            UpdateDetails(row);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or System.Security.SecurityException)
        {
            if (!token.IsCancellationRequested && Selected == row)
            {
                SetActionVerdicts(ProcessOutcome.AccessDenied, ProcessOutcome.AccessDenied);
                UpdateDetails(row);
                ActionStatus = L("Outcome.AccessDenied");
            }
        }
        finally
        {
            if (ReferenceEquals(_detail, detail)) _detail = null;
            detail.Dispose();
        }
    }

    private void UpdateDetails(ProcessRow row)
    {
        var s = row.Sample;
        var loc = LocalizationService.Current;
        var parent = _rows.Values.FirstOrDefault(r => !r.Exited && ProcessHierarchy.IsChild(r.Sample, s));
        var birth = s.Id.Verified ? DateTimeOffset.FromFileTime(s.Id.Created).ToLocalTime() : (DateTimeOffset?)null;
        var identification = ProcessKnowledge.Identify(s.Executable, s.Path, row.File);
        var known = identification is Identification.Application or Identification.Windows ? ProcessKnowledge.Find(row.Executable) : null;
        var description = known is not null ? L("Advice." + known.Kind) :
            identification == Identification.WinCore ? L("Advice.WinCore") : L("Advice.Unknown");
        if (row.Window.Pattern == CpuPattern.Persistent) description += Environment.NewLine + L("Advice.Persistent");
        if (row.Window.Pattern == CpuPattern.Spike) description += Environment.NewLine + L("Advice.Spike");
        Details = string.Join(Environment.NewLine,
            $"{row.DisplayName} · {row.Executable} · PID {row.Pid}",
            $"{row.State} · {row.Protection} · {L("Identity." + identification)}",
            $"{L("Parent")}: {(parent is null ? L("Unavailable") : $"{parent.Executable} (PID {parent.Pid})")}",
            $"{L("Created")}: {birth?.ToString("G", loc.Culture) ?? L("Unavailable")}  ·  {L("Uptime")}: {((DateTimeOffset.Now - birth)?.ToString(@"d\.hh\:mm\:ss") ?? L("Unavailable"))}",
            $"{L("Session")}: {s.Session?.ToString(loc.Culture) ?? L("Unavailable")}  ·  {L("Owner")}: {_identity.User ?? L("Unavailable")}",
            $"{L("Path")}: {s.Path ?? L("Unavailable")}",
            $"{L("Company")}: {row.File?.Company ?? L("Unavailable")}  ·  {L("Description")}: {row.File?.Description ?? L("Unavailable")}",
            $"{L("Signature")}: {L("Signature." + (row.File?.Signature ?? SignatureState.Unavailable))}  ·  {row.File?.Publisher ?? L("Unavailable")}",
            $"{L("Cpu")}: {row.CpuText}  ·  {L("Gpu")}: {row.GpuText}  ·  {L("ProcessVram")}: {Bytes(s.GpuMemory?.Dedicated)}  ·  {L("ProcessGpuShared")}: {Bytes(s.GpuMemory?.Shared)}  ·  {L("Network")}: {L("NetworkNote")}",
            $"{L("ProcessMemory")}: {row.RamText}  ·  {L("WorkingSet")}: {row.WorkingSetText}  ·  {L("Private")}: {Bytes(s.PrivateBytes)}",
            $"{L("Read")}: {Bytes(s.ReadRate, true)}  ·  {L("Write")}: {Bytes(s.WriteRate, true)}  ·  {L("Threads")}: {s.Threads}  ·  {L("Handles")}: {s.Handles?.ToString(loc.Culture) ?? L("Unavailable")}",
            "", description, known?.Reference ?? "", "", MayAct ? L("Action.Available") : L("Action.Policy"));
        DetailHistory = row.Window.Copy();
        Purpose = description;
        ActionHint = row.Exited ? L("Exited") : Paused ? L("Outcome.Busy") :
            MayAct && MayClose ? L("Action.Available") : !MayAct ? TerminateActionHelp :
            // A missing window only rules out a normal close; ending the process stays available.
            _closeVerdict == ProcessOutcome.NoWindow ? L("Action.EndWithoutWindow") : CloseActionHelp;
        string Unavailable(string? value) => string.IsNullOrWhiteSpace(value) ? L("Unavailable") : value;
        SyncFields(_essentials,
        [
            (L("Company"), Unavailable(row.File?.Company)),
            (L("Signature"), L("Signature." + (row.File?.Signature ?? SignatureState.Unavailable)) +
                (row.File?.Publisher is { Length: > 0 } publisher ? " · " + publisher : "")),
            (L("Identity"), L("Identity." + identification)),
            (L("Uptime"), (DateTimeOffset.Now - birth)?.ToString(@"d\.hh\:mm\:ss", CultureInfo.InvariantCulture) ?? L("Unavailable")),
            (L("Path"), Unavailable(s.Path)),
            (L("ProtectionLabel"), row.Protection)
        ]);
        SyncFields(_advanced,
        [
            (L("Parent"), parent is null ? L("Unavailable") : $"{parent.Executable} (PID {parent.Pid})"),
            (L("Created"), birth?.ToString("G", loc.Culture) ?? L("Unavailable")),
            (L("Session"), s.Session?.ToString(loc.Culture) ?? L("Unavailable")),
            (L("Owner"), Unavailable(_identity.User)),
            (L("Description"), Unavailable(row.File?.Description)),
            (L("WorkingSet"), row.WorkingSetText),
            (L("Private"), Bytes(s.PrivateBytes)),
            (L("Read"), Bytes(s.ReadRate, true)),
            (L("Write"), Bytes(s.WriteRate, true)),
            (L("Threads"), s.Threads.ToString(loc.Culture)),
            (L("Handles"), s.Handles?.ToString(loc.Culture) ?? L("Unavailable")),
            (L("ProcessVram"), Bytes(s.GpuMemory?.Dedicated)),
            (L("ProcessGpuShared"), Bytes(s.GpuMemory?.Shared)),
            (L("Network"), L("NetworkNote"))
        ]);
    }

    private static void SyncHighlights(System.Collections.ObjectModel.ObservableCollection<ProcessHighlight> target, IReadOnlyList<ProcessHighlight> source)
    {
        for (var i = 0; i < source.Count; i++)
        {
            if (i < target.Count) target[i].CopyFrom(source[i]);
            else target.Add(source[i]);
        }
        while (target.Count > source.Count) target.RemoveAt(target.Count - 1);
    }

    private static void SyncFields(System.Collections.ObjectModel.ObservableCollection<DetailField> target, IReadOnlyList<(string Label, string Value)> source)
    {
        for (var i = 0; i < source.Count; i++)
        {
            var (label, value) = source[i];
            if (i < target.Count)
            {
                target[i].Label = label;
                target[i].Value = value;
            }
            else target.Add(new(label, value));
        }
        while (target.Count > source.Count) target.RemoveAt(target.Count - 1);
    }

    internal Task ActAsync(ProcessAction action, Func<string, string, bool> confirm)
    {
        if (ActionInProgress || !_active || Selected is not { Exited: false } row) return Task.CompletedTask;
        _acting = RunActionAsync(row.Sample, action, confirm);
        return _acting;
    }

    private async Task RunActionAsync(ProcessSample selected, ProcessAction action, Func<string, string, bool> confirm)
    {
        ActionInProgress = true;
        ActionStatus = "";
        ActionDetail = "";
        ActionGlyph = "";
        var dispatcher = Dispatcher.CurrentDispatcher;
        using var actionCts = new CancellationTokenSource();
        _actionCts = actionCts;
        var token = actionCts.Token;
        IReadOnlyList<ProcessActionResult> results;
        try
        {
            if (Paused || !_active || !OperationsIdle())
                results = [new(selected, ProcessOutcome.Busy)];
            else
            {
                var prepared = await Task.Run(() => _actions.Prepare(selected, action, token), token);
                if (prepared.Plan is not { } plan) results = [new(prepared.BlockedMember ?? selected, prepared.Outcome)];
                else if (token.IsCancellationRequested || !_active || Selected?.Sample.Id != selected.Id)
                    results = [new(selected, ProcessOutcome.Cancelled)];
                else if (action != ProcessAction.Close && !confirm("ProcessMonitor.Action." + action, ConfirmationText(plan)))
                    results = [new(selected, ProcessOutcome.Cancelled)];
                else if (token.IsCancellationRequested || !_active || Paused)
                    results = [new(selected, ProcessOutcome.Cancelled)];
                else
                    results = await Task.Run(() => _actions.ExecuteAsync(plan,
                        callback => dispatcher.InvokeAsync(callback).Task, OperationsIdle, token), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { results = [new(selected, ProcessOutcome.Cancelled)]; }
        catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException)
        {
            DiagnosticTrace.Operation("process-monitor.action", ex, "request could not be confirmed");
            results = [new(selected, ProcessOutcome.Failed)];
        }
        finally
        {
            if (ReferenceEquals(_actionCts, actionCts)) _actionCts = null;
        }

        var overall = Summarize(results, action);
        ActionStatus = L("Outcome." + overall);
        ActionGlyph = overall switch
        {
            ProcessOutcome.Closed or ProcessOutcome.Terminated or ProcessOutcome.AlreadyExited => "\uE73E",
            ProcessOutcome.Partial or ProcessOutcome.Unconfirmed => "\uE7BA",
            ProcessOutcome.Cancelled => "\uE711",
            ProcessOutcome.Blocked or ProcessOutcome.SecurityComponent => "\uE72E",
            _ => "\uE783"
        };
        var showMembers = results.Count > 1 || action == ProcessAction.Tree && results[0].Target.Id != selected.Id;
        ActionDetail = !showMembers ? "" : L("Results.Header") + Environment.NewLine + string.Join(Environment.NewLine,
            results.Select(result => $"{result.Target.Executable} (PID {result.Target.Id.Pid}) — {L("Outcome." + result.Outcome)}"));
        try
        {
            var records = new List<HistoryRecord>();
            if (action == ProcessAction.Tree && results.Count > 1)
                records.Add(Record(selected, action, overall));
            records.AddRange(results.Select(result => Record(result.Target, action, result.Outcome)));
            await _history.AddRangeAsync(records);
            await ReloadHistoryAsync();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("process-monitor.history", error, "action history could not be written");
            ActionStatus += " · " + L("HistoryFailed");
        }
        finally { ActionInProgress = false; }
    }

    /// <summary>
    /// Everything the owner needs to authorise a forced end: the forced nature, who is targeted, how many processes are in
    /// the set and in which order they end, and which tree members the policy keeps running and why.
    /// </summary>
    internal static string ConfirmationText(ProcessPlan plan)
    {
        var nl = Environment.NewLine;
        var kept = plan.Kept.Select(result => result.Target.Id).ToHashSet();
        var ending = plan.Members.Where(member => !kept.Contains(member.Id)).ToArray();
        var members = ending.Select(member => $"• {member.Executable} (PID {member.Id.Pid})");
        var count = ending.Length == 1
            ? L("Confirm.CountOne")
            : LocalizationService.Current.Format("ProcessMonitor.Confirm.Count", ending.Length);
        var policy = plan.Kept.Count == 0 ? L("Confirm.NoProtected") : L("Confirm.Kept") + nl + string.Join(nl,
            plan.Kept.Select(result => $"• {result.Target.Executable} (PID {result.Target.Id.Pid}) — {L("Outcome." + result.Outcome)}"));
        return L("Confirm.Forced") + nl + L("ConfirmRisk") + nl + nl + count + nl +
            string.Join(nl, members) + nl + nl + policy;
    }

    internal static ProcessOutcome Summarize(IReadOnlyList<ProcessActionResult> results, ProcessAction action)
    {
        if (results.Count == 1) return results[0].Outcome;
        if (results.All(r => r.Outcome == ProcessOutcome.AlreadyExited)) return ProcessOutcome.AlreadyExited;
        // Nothing is left running, whether each member was ended here or went down with the others.
        if (results.All(r => r.Outcome is ProcessOutcome.Terminated or ProcessOutcome.AlreadyExited)) return ProcessOutcome.Terminated;
        if (results.Any(r => r.Outcome is ProcessOutcome.Terminated or ProcessOutcome.AlreadyExited)) return ProcessOutcome.Partial;
        if (results.Any(r => r.Outcome == ProcessOutcome.Unconfirmed)) return ProcessOutcome.Unconfirmed;
        return results.FirstOrDefault(r => r.Outcome != ProcessOutcome.Skipped)?.Outcome ?? ProcessOutcome.Failed;
    }

    private static HistoryRecord Record(ProcessSample target, ProcessAction action, ProcessOutcome outcome) => new()
    {
        Type = HistoryType.ProcessMonitor,
        Target = $"{target.Executable} (PID {target.Id.Pid})",
        Details = LocalizationService.Source($"ProcessMonitor.Action.{action}"),
        Message = LocalizationService.Source($"ProcessMonitor.Outcome.{outcome}"),
        Status = outcome switch
        {
            ProcessOutcome.Closed or ProcessOutcome.Terminated => HistoryStatus.Success,
            ProcessOutcome.Cancelled => HistoryStatus.Cancelled,
            ProcessOutcome.Unconfirmed or ProcessOutcome.Partial => HistoryStatus.Interrupted,
            ProcessOutcome.Failed or ProcessOutcome.AccessDenied => HistoryStatus.Failure,
            _ => HistoryStatus.NotExecutable
        }
    };

    internal static ProcessHistoryEntry HistoryEntry(HistoryRecord record)
    {
        var culture = LocalizationService.Current.Culture;
        var result = PresentationText.Translate(record.Message, culture);
        string Is(string outcome) => PresentationText.Translate(LocalizationService.Source($"ProcessMonitor.Outcome.{outcome}"), culture);
        var (key, glyph) = record.Status switch
        {
            HistoryStatus.Success => ("Success", "\uE73E"),
            HistoryStatus.Cancelled => ("Cancelled", "\uE711"),
            HistoryStatus.Failure => ("Failed", "\uE783"),
            HistoryStatus.Interrupted when result == Is("Partial") => ("Partial", "\uE7BA"),
            HistoryStatus.Interrupted => ("Unconfirmed", "\uE897"),
            _ => ("Blocked", "\uE72E")
        };
        return new(record.Timestamp.LocalDateTime.ToString("g", culture), PresentationText.Translate(record.Details, culture),
            record.Target, result, L("History.Result." + key), glyph, key);
    }

    private async Task ReloadHistoryAsync()
    {
        try
        {
            var records = await _history.QueryAsync(new() { Type = HistoryType.ProcessMonitor, Limit = 100 });
            if (!_active && !_closed) return;
            HistoryRecords = records;
            HistoryItems = records.Select(HistoryEntry).ToArray();
            Records = records.Select(record => $"{record.Timestamp.LocalDateTime:g} · " +
                $"{PresentationText.Translate(record.Details, LocalizationService.Current.Culture)} · {record.Target} · " +
                PresentationText.Translate(record.Message, LocalizationService.Current.Culture)).ToArray();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("process-monitor.history", error, "action history could not be read");
            if (_active) { Records = [L("HistoryFailed")]; HistoryItems = []; }
        }
    }
}
