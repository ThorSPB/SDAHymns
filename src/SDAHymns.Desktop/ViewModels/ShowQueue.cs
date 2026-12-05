using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.Localization;

namespace SDAHymns.Desktop.ViewModels;

/// <summary>Where a queued hymn is in the show.</summary>
public enum QueueState
{
    Queued,
    Next,
    Now,
    Sung,
}

/// <summary>A hymn in the queue.</summary>
public sealed partial class QueueItem(Hymn hymn) : ObservableObject
{
    public Hymn Hymn { get; } = hymn;

    public int Number => Hymn.Number;

    public string Title => Hymn.Title;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNow), nameof(IsNext), nameof(IsSung), nameof(IsNowOrNext))]
    private QueueState _state;

    /// <summary>The live hymn and the next one are the bold rows.</summary>
    public bool IsNowOrNext => State is QueueState.Now or QueueState.Next;

    public bool IsNow => State == QueueState.Now;

    public bool IsNext => State == QueueState.Next;

    public bool IsSung => State == QueueState.Sung;
}

/// <summary>
/// What the presentation asks of a running show: is there a hymn after this one, or before it,
/// and go there (docs/DECISIONS.md D7).
/// </summary>
public interface IShowContinuation
{
    /// <summary>A press on the end slide goes on to another hymn instead of closing the display.</summary>
    bool CanContinue { get; }

    /// <summary>Back on the first slide goes to the hymn shown before.</summary>
    bool CanGoBack { get; }

    /// <summary>What the end slide says when the show goes on; null = the plain PowerPoint line.</summary>
    string? EndAnnouncement { get; }

    void Continue();

    void GoBack();

    /// <summary>The display closed: the trail of shown hymns is dropped.</summary>
    void ShowEnded();

    event Action? Changed;
}

/// <summary>
/// The queue and the show's trail (D7). Queueing is explicit; Enter always shows now. With
/// <see cref="AutoContinue"/> on, the end slide names the next hymn and the next press shows its
/// title slide; Back crosses into the hymn shown before; the trail is dropped when the display
/// closes. The queue in use is saved as it changes and kept in the history.
/// </summary>
public sealed partial class ShowQueue : ObservableObject, IShowContinuation
{
    private readonly MainWindowViewModel _presentation;
    private readonly IQueueStore? _store;

    /// <summary>Hymns shown in this show, in order; <see cref="_at"/> is the one on screen.</summary>
    private readonly List<Hymn> _trail = [];
    private int _at = -1;
    private int? _planId;

    /// <summary>The kept queue (ServicePlan) this queue is saved as; null until something is added.</summary>
    public int? PlanId => _planId;
    private readonly SemaphoreSlim _saving = new(1, 1);   // one store call at a time: it holds one context

    public ShowQueue(MainWindowViewModel presentation, IQueueStore? store = null)
    {
        _presentation = presentation;
        _store = store;
        _presentation.Continuation = this;
        Items.CollectionChanged += (_, _) => Refresh();
    }

    public ObservableCollection<QueueItem> Items { get; } = [];

    public event Action? Changed;

    /// <summary>
    /// Continuă cu următorul imn: the end slide names the next hymn and a press shows it. On by
    /// default; off, the end slide closes the display as D3 and N starts the next hymn.
    /// </summary>
    [ObservableProperty]
    private bool _autoContinue;

    partial void OnAutoContinueChanged(bool value) => Refresh();

    public bool HasItems => Items.Count > 0;

    public int Count => Items.Count;

    /// <summary>The first hymn still waiting.</summary>
    public QueueItem? NextItem => Items.FirstOrDefault(i => i.State is QueueState.Queued or QueueState.Next);

    /// <summary>What a press on the end slide shows: forward on the trail, or the next queued hymn.</summary>
    private Hymn? Upcoming =>
        _at >= 0 && _at < _trail.Count - 1 ? _trail[_at + 1]
        : AutoContinue && PlayingQueue ? NextItem?.Hymn
        : null;

    /// <summary>
    /// The hymn on screen is one of the queue's (ACUM). Only then does Continuă go on to the next
    /// one: a hymn typed and shown by itself ends like PowerPoint, the queue waits (the operator).
    /// </summary>
    public bool PlayingQueue => Items.Any(i => i.State == QueueState.Now);

    public bool CanContinue => Upcoming is not null && _at >= 0;

    /// <summary>The hymn a press on the end slide goes on to; null when the press closes the display.</summary>
    public Hymn? UpcomingHymn => CanContinue ? Upcoming : null;

    public bool CanGoBack => _at > 0;

    /// <summary>The hymn Back on a first slide returns to ("Înapoi la 24").</summary>
    public Hymn? Previous => _at > 0 ? _trail[_at - 1] : null;

    public string? EndAnnouncement =>
        CanContinue && Upcoming is { } next
            ? Strings.Format("slide.endNext", ("n", next.Number), ("t", next.Title))
            : null;

    // ------------------------------------------------------------------ editing

    public void Add(Hymn hymn)
    {
        Remember(null);
        Append(new QueueItem(hymn));
        _ = SaveAsync();
    }

    public void Remove(QueueItem item)
    {
        Remember(Strings.Format("undo.queueRemoved", ("n", item.Number)));
        if (ReferenceEquals(item, ClosingItem))
        {
            ClosingPinned = false;
        }

        Items.Remove(item);
        _ = SaveAsync();
    }

    // ------------------------------------------------------------------ the compact remote's two slots (D33)

    /// <summary>
    /// The last hymn is the closing hymn (the compact remote's ÎNCHIDERE): it stays last, and a hymn added any
    /// other way goes before it. The opening hymn (DESCHIDERE) is simply the first (the operator, 2026-12-05).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OpeningItem), nameof(ClosingItem), nameof(BetweenCount))]
    private bool _closingPinned;

    /// <summary>DESCHIDERE: the first hymn, unless the queue holds only the closing one.</summary>
    public QueueItem? OpeningItem => ClosingPinned && Items.Count == 1 ? null : Items.FirstOrDefault();

    /// <summary>ÎNCHIDERE: the last hymn, once one was set as the closing hymn.</summary>
    public QueueItem? ClosingItem => ClosingPinned ? Items.LastOrDefault() : null;

    /// <summary>The hymns between the two slots: the compact remote's "+N".</summary>
    public int BetweenCount => Items.Count - (OpeningItem is null ? 0 : 1) - (ClosingItem is null ? 0 : 1);

    private void Append(QueueItem item)
    {
        if (ClosingPinned && Items.Count > 0)
        {
            Items.Insert(Items.Count - 1, item);
        }
        else
        {
            Items.Add(item);
        }
    }

    /// <summary>DESCHIDERE gets a hymn (typed in its slot); null empties the slot.</summary>
    public void SetOpening(Hymn? hymn)
    {
        if (hymn?.Id == OpeningItem?.Hymn.Id)
        {
            return;
        }

        Remember(null);
        if (OpeningItem is { } opening)
        {
            if (hymn is null)
            {
                Items.Remove(opening);
            }
            else
            {
                Items[Items.IndexOf(opening)] = new QueueItem(hymn);
            }
        }
        else if (hymn is not null)
        {
            Items.Insert(0, new QueueItem(hymn));
        }

        _ = SaveAsync();
    }

    /// <summary>ÎNCHIDERE gets a hymn: it becomes the last one and stays last; null empties the slot.</summary>
    public void SetClosing(Hymn? hymn)
    {
        if (hymn?.Id == ClosingItem?.Hymn.Id)
        {
            return;
        }

        Remember(null);
        if (ClosingItem is { } closing)
        {
            if (hymn is null)
            {
                ClosingPinned = false;
                Items.Remove(closing);
            }
            else
            {
                Items[^1] = new QueueItem(hymn);
            }
        }
        else if (hymn is not null)
        {
            // pinned first: the change below is announced with the new hymn already the closing one
            ClosingPinned = true;
            Items.Add(new QueueItem(hymn));
        }

        _ = SaveAsync();
    }

    public void Move(QueueItem item, int delta)
    {
        var from = Items.IndexOf(item);
        var to = Math.Clamp(from + delta, 0, Items.Count - 1);
        if (from >= 0 && to != from)
        {
            Remember(Strings.Get("undo.queueMoved"));
            Items.Move(from, to);
            _ = SaveAsync();
        }
    }

    // ------------------------------------------------------------------ undo / redo (D32)

    private sealed record Snapshot(IReadOnlyList<(Hymn Hymn, QueueState State)> Items, bool ClosingPinned);

    private readonly List<Snapshot> _undo = [];
    private readonly List<Snapshot> _redo = [];

    /// <summary>
    /// A change that can be undone, and what to say about it (removed, moved, cleared); null for one that needs
    /// no word (a hymn added). The main window shows it in a toast, the remote in the queue's last row (8 s).
    /// </summary>
    public event Action<string?>? Undoable;

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    private Snapshot Current() => new(Items.Select(i => (i.Hymn, i.State)).ToList(), ClosingPinned);

    /// <summary>Notes the queue as it is, before a change; a new change forgets what was undone.</summary>
    private void Remember(string? what)
    {
        _undo.Add(Current());
        if (_undo.Count > 50)
        {
            _undo.RemoveAt(0);
        }

        _redo.Clear();
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        Undoable?.Invoke(what);
    }

    public void Undo() => Step(_undo, _redo);

    public void Redo() => Step(_redo, _undo);

    private void Step(List<Snapshot> from, List<Snapshot> to)
    {
        if (from.Count == 0)
        {
            return;
        }

        var snapshot = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(Current());
        ClosingPinned = snapshot.ClosingPinned;
        Items.Clear();
        foreach (var (hymn, state) in snapshot.Items)
        {
            Items.Add(new QueueItem(hymn) { State = state });
        }

        // What is on screen may have changed meanwhile: ACUM follows the show, not the snapshot.
        if (_presentation.CurrentHymn is { } live && _presentation.IsDisplayWindowOpen)
        {
            MarkShown(live);
        }
        else
        {
            foreach (var item in Items.Where(i => i.State == QueueState.Now))
            {
                item.State = QueueState.Sung;
            }

            Refresh();
        }

        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        _ = SaveAsync();
    }

    /// <summary>Empties the queue; it stays in the history (Golește); Ctrl Z brings it back.</summary>
    public async Task ClearAsync()
    {
        if (Items.Count > 0)
        {
            Remember(Strings.Get("undo.queueCleared"));
        }

        ClosingPinned = false;
        Items.Clear();
        if (_store is not null)
        {
            await _saving.WaitAsync();
            try
            {
                await _store.ReleaseCurrentAsync(_planId);
            }
            finally
            {
                _saving.Release();
            }
        }

        _planId = null;
    }

    /// <summary>The queue in use when the app last closed.</summary>
    public async Task RestoreAsync()
    {
        if (_store is null)
        {
            return;
        }

        var (id, hymns) = await _store.LoadCurrentAsync();
        _planId = id;
        Items.Clear();
        foreach (var hymn in hymns)
        {
            Items.Add(new QueueItem(hymn));
        }
    }

    /// <summary>Replaces the queue with a kept one, or adds its hymns at the end.</summary>
    public async Task LoadAsync(int planId, bool append)
    {
        if (_store is null)
        {
            return;
        }

        var hymns = await _store.GetHymnsAsync(planId);
        if (!append)
        {
            await ClearAsync();
        }

        foreach (var hymn in hymns)
        {
            Append(new QueueItem(hymn));
        }

        await SaveAsync();
    }

    private async Task SaveAsync()
    {
        if (_store is null)
        {
            return;
        }

        var hymnIds = Items.Select(i => i.Hymn.Id).ToList();
        await _saving.WaitAsync();
        try
        {
            var name = DateTime.Now.ToString("dddd d MMM, HH:mm", CultureInfo.CurrentUICulture);
            name = char.ToUpper(name[0], CultureInfo.CurrentUICulture) + name[1..];
            _planId = await _store.SaveCurrentAsync(_planId, hymnIds, name);
        }
        catch (Exception)
        {
            // Keeping the queue is a convenience; failing to must never stop the show.
        }
        finally
        {
            _saving.Release();
        }
    }

    // ------------------------------------------------------------------ running the show

    /// <summary>Shows a hymn now (Enter, ▶ on a queued row, N): its title slide, on the display.</summary>
    public async Task ShowAsync(Hymn hymn)
    {
        // A new hymn drops whatever was ahead on the trail: the show goes on from here.
        if (_at < _trail.Count - 1)
        {
            _trail.RemoveRange(_at + 1, _trail.Count - _at - 1);
        }

        _trail.Add(hymn);
        _at = _trail.Count - 1;

        // Nothing waiting in the queue: the hymn shown joins it (D26), so a hymn added while it is on
        // screen follows it back to back (with Continuă on). A queue with hymns waiting is left alone: a
        // hymn typed beside it ends like PowerPoint (D16). Kept only once the queue holds something
        // else, so a lone typed hymn never fills the history with one-hymn queues.
        if (!Items.Any(i => i.State is QueueState.Queued or QueueState.Next) && !Items.Any(i => i.Hymn.Id == hymn.Id && i.State != QueueState.Sung))
        {
            Items.Add(new QueueItem(hymn));
            if (_planId is not null)
            {
                _ = SaveAsync();
            }
        }

        await LoadAsync(hymn, toEnd: false);
    }

    /// <summary>Shows the first hymn still waiting (N, Pornește).</summary>
    public Task ShowNextAsync() => NextItem is { } next ? ShowAsync(next.Hymn) : Task.CompletedTask;

    public void Continue()
    {
        if (!CanContinue || Upcoming is not { } next)
        {
            return;
        }

        if (_at < _trail.Count - 1)
        {
            _at++;
            _ = LoadAsync(next, toEnd: false);
        }
        else
        {
            _ = ShowAsync(next);
        }
    }

    public void GoBack()
    {
        if (!CanGoBack)
        {
            return;
        }

        _at--;
        _ = LoadAsync(_trail[_at], toEnd: true);
    }

    /// <summary>
    /// The display closed: the trail is dropped, the hymn that was on screen counts as sung, and a
    /// queue with nothing left waiting is done - it empties itself, kept in the history (D13).
    /// </summary>
    public void ShowEnded()
    {
        _trail.Clear();
        _at = -1;
        foreach (var item in Items.Where(i => i.State == QueueState.Now))
        {
            item.State = QueueState.Sung;
        }

        if (Items.Count > 0 && Items.All(i => i.State == QueueState.Sung))
        {
            _ = ClearAsync();
        }

        Refresh();
    }

    private async Task LoadAsync(Hymn hymn, bool toEnd)
    {
        await _presentation.LoadHymnDirectlyAsync(hymn);
        _presentation.IsBlanked = false;
        if (toEnd)
        {
            // Back into the hymn before: its last screen of lyrics, not its end slide.
            var slides = _presentation.Slides;
            _presentation.GoToSlide(slides.Count(s => s.Kind != SlideKind.End) - 1);
        }

        MarkShown(hymn);
    }

    /// <summary>The hymn on screen is ACUM; the one before it is sung; the first waiting one is URMEAZĂ.</summary>
    private void MarkShown(Hymn hymn)
    {
        var now = Items.FirstOrDefault(i => i.Hymn.Id == hymn.Id && i.State != QueueState.Sung)
            ?? Items.FirstOrDefault(i => i.Hymn.Id == hymn.Id);
        foreach (var item in Items.Where(i => i.State == QueueState.Now && i != now))
        {
            item.State = QueueState.Sung;
        }

        if (now is not null)
        {
            now.State = QueueState.Now;
        }

        Refresh();
    }

    private void Refresh()
    {
        var next = Items.FirstOrDefault(i => i.State is QueueState.Queued or QueueState.Next);
        foreach (var item in Items.Where(i => i.State is QueueState.Queued or QueueState.Next))
        {
            item.State = item == next ? QueueState.Next : QueueState.Queued;
        }

        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(NextItem));
        OnPropertyChanged(nameof(CanContinue));
        OnPropertyChanged(nameof(UpcomingHymn));
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(Previous));
        OnPropertyChanged(nameof(EndAnnouncement));
        OnPropertyChanged(nameof(OpeningItem));
        OnPropertyChanged(nameof(ClosingItem));
        OnPropertyChanged(nameof(BetweenCount));
        Changed?.Invoke();
    }
}
