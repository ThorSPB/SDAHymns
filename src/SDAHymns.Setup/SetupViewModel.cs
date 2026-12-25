using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SDAHymns.Core.Setup;
using SDAHymns.Desktop.Localization;

namespace SDAHymns.Setup;

public enum SetupStage
{
    Ready,
    Installing,
    Done,
    Failed,
}

/// <summary>The setup window: where, install, done (D38).</summary>
public sealed partial class SetupViewModel : ObservableObject
{
    private readonly Installer _installer;

    public SetupViewModel(Installer installer)
    {
        _installer = installer;
        _desktopIcon = installer.Existing is null || Installer.HasDesktopIcon;
        _isRunning = Installer.IsRunning;
        _folder = "";
        Choose(installer.Existing?.Folder ?? Installer.ProgramsFolder);
        if (installer.Payload is null)
        {
            Fail(SetupFailure.Damaged);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady), nameof(IsInstalling), nameof(IsDone), nameof(IsFailed), nameof(CanClose))]
    private SetupStage _stage;

    public bool IsReady => Stage == SetupStage.Ready;

    public bool IsInstalling => Stage == SetupStage.Installing;

    public bool IsDone => Stage == SetupStage.Done;

    public bool IsFailed => Stage == SetupStage.Failed;

    /// <summary>Not while files are being replaced.</summary>
    public bool CanClose => !IsInstalling;

    /// <summary>"0.24.0 → 0.25.0", or "Versiunea 0.25.0" on a computer without it.</summary>
    public string Versions => _installer.Payload is not { } p ? ""
        : _installer.Existing is { } old && old.Version != p.Version ? $"{old.Version} → {p.Version}"
        : Strings.Format("setup.version", ("v", p.Version));

    // ------------------------------------------------------------------ where

    [ObservableProperty]
    private string _folder;

    /// <summary>One line under the folder: what is wrong with it, or what will happen.</summary>
    [ObservableProperty]
    private string _note = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    private bool _isFolderOk;

    [ObservableProperty]
    private bool _desktopIcon;

    private readonly bool _isRunning;

    /// <summary>"Actualizează" over another version; the same one again, or none, is "Instalează".</summary>
    public string InstallText => Strings.Get(_installer.Existing is { } old && old.Version != _installer.Payload?.Version ? "setup.update" : "setup.install");

    /// <summary>A folder picked in Windows' dialog (or the first one offered).</summary>
    public void Choose(string picked)
    {
        Folder = InstallFolder.Within(picked);
        var check = InstallFolder.Check(Folder, _installer.BytesNeeded);
        IsFolderOk = check.IsOk;
        Note = check.Problem switch
        {
            FolderProblem.HoldsFiles => Strings.Format("setup.problem.files", ("names", string.Join(", ", check.Strangers))),
            FolderProblem.NotSuitable => Strings.Get("setup.problem.unsuitable"),
            FolderProblem.NoSpace => Strings.Format("setup.problem.space", ("mb", _installer.BytesNeeded / 1048576)),
            _ => Plan(),
        };
    }

    /// <summary>What pressing Instalează does here beyond installing, most surprising first.</summary>
    private string Plan()
    {
        var notes = new List<string>();
        if (_installer.Existing is { } old)
        {
            var same = string.Equals(old.Folder, Folder, StringComparison.OrdinalIgnoreCase);
            var newer = _installer.Payload is { } p && IsNewer(old.Version, p.Version);
            notes.Add(!same ? Strings.Format("setup.note.moves", ("path", old.Folder))
                : Strings.Format(newer ? "setup.note.older" : "setup.note.replaces", ("v", old.Version)));
        }

        if (!InstallFolder.CanWrite(Folder))
        {
            notes.Add(Strings.Get("setup.note.admin"));
        }

        if (_isRunning)
        {
            notes.Add(Strings.Get("setup.note.running"));
        }

        return string.Join(" ", notes);
    }

    private static bool IsNewer(string a, string b) =>
        Version.TryParse(a.Split('-')[0], out var x) && Version.TryParse(b.Split('-')[0], out var y) && x > y;

    // ------------------------------------------------------------------ install

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressText))]
    private double _progress;

    /// <summary>Windows' question is up (the window behind it says why).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressText))]
    private bool _isAsking;

    public string ProgressText => IsAsking ? Strings.Get("setup.asking") : Strings.Format("setup.installing", ("p", (int)Math.Round(Progress)));

    [RelayCommand(CanExecute = nameof(IsFolderOk))]
    private async Task InstallAsync()
    {
        Progress = 0;
        IsAsking = !InstallFolder.CanWrite(Folder);
        Stage = SetupStage.Installing;
        try
        {
            await _installer.InstallAsync(Folder, DesktopIcon, askAdministrator: true, new Progress<double>(p =>
            {
                IsAsking = false;
                Progress = p * 100;
            }));
            Progress = 100;
            await Task.Delay(250);   // the full bar, for a moment
            Stage = SetupStage.Done;
        }
        catch (SetupException ex)
        {
            Installer.Log(ex.ToString());
            Fail(ex.Reason, ex.Message);
        }
        catch (Exception ex)
        {
            Installer.Log(ex.ToString());
            Fail(SetupFailure.Other);
        }
    }

    // ------------------------------------------------------------------ after

    [ObservableProperty]
    private string _failure = "";

    /// <summary>Permission was refused: the user's own folder needs none.</summary>
    [ObservableProperty]
    private bool _canInstallJustForMe;

    [ObservableProperty]
    private bool _canRetry;

    private void Fail(SetupFailure reason, string message = "")
    {
        CanInstallJustForMe = reason == SetupFailure.Denied && Folder != Installer.UserFolder;
        CanRetry = reason != SetupFailure.Damaged;
        Failure = reason switch
        {
            SetupFailure.Denied => Strings.Get("setup.failed.denied"),
            SetupFailure.InUse => Strings.Get("setup.failed.inUse"),
            SetupFailure.Damaged => Strings.Get("setup.failed.damaged"),
            SetupFailure.NoRoom => Strings.Format("setup.failed.room", ("drive", message.Split(' ')[0]), ("mb", message.Split(' ')[^1])),
            SetupFailure.NotUndone => Strings.Get("setup.failed.notUndone"),
            _ => Strings.Format("setup.failed.other", ("path", Installer.LogFile)),
        };
        Stage = SetupStage.Failed;
    }

    /// <summary>Back to the first page, looking at the folder again.</summary>
    [RelayCommand]
    private void Retry()
    {
        Choose(Folder);
        Stage = SetupStage.Ready;
    }

    [RelayCommand]
    private Task InstallJustForMeAsync()
    {
        Choose(Installer.UserFolder);
        return IsFolderOk ? InstallAsync() : Back();

        Task Back()
        {
            Stage = SetupStage.Ready;
            return Task.CompletedTask;
        }
    }

    public event Action? CloseRequested;

    [RelayCommand]
    private void Open()
    {
        Installer.Open(Folder);
        CloseRequested?.Invoke();
    }

    [RelayCommand]
    private void Close()
    {
        if (CanClose)
        {
            CloseRequested?.Invoke();
        }
    }
}
