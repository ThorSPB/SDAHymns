using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using SDAHymns.Core.Data;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.ViewModels;
using SDAHymns.Desktop.ViewModels.Settings;

namespace SDAHymns.Tests.ViewModels.Settings;

/// <summary>
/// Profiluri de afișare (design boards 05, 06): styles first and read-only, copies to change,
/// a draft per profile until Salvează, and the live show on the saved values at once.
/// </summary>
public sealed class ProfilesViewModelTests : IDisposable
{
    private readonly HymnsContext _context;
    private readonly MainWindowViewModel _live;
    private readonly ProfilesViewModel _vm;

    public ProfilesViewModelTests()
    {
        Strings.Use("ro");
        var options = new DbContextOptionsBuilder<HymnsContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        _context = new HymnsContext(options);
        _context.Database.EnsureCreated();

        var hymns = new Mock<IHymnDisplayService>();
        hymns.Setup(h => h.GetHymnByNumberAsync(It.IsAny<int>(), "crestine")).ReturnsAsync((int n, string _) => Sample(n));
        _live = new MainWindowViewModel(hymns.Object, Mock.Of<IUpdateService>(), Mock.Of<ISearchService>(),
            new DisplayProfileService(_context), Mock.Of<IAudioPlayerService>(), Mock.Of<ISettingsService>());
        _vm = new ProfilesViewModel(() => new DisplayProfileService(_context), () => hymns.Object, _live);
    }

    public void Dispose() => _context.Dispose();

    private static Hymn Sample(int number) => new()
    {
        Id = number,
        Number = number,
        Title = "Măriți pe Isus prin cântare",
        Verses =
        [
            new() { VerseNumber = 1, DisplayOrder = 1, Content = "Măriți pe Isus prin cântare,\nSlăviți-L cu toții în cor," },
            new() { VerseNumber = 0, DisplayOrder = 2, Content = "Cântați, 'nălțați,", Label = "Refren", IsInline = true },
            new() { VerseNumber = 2, DisplayOrder = 3, Content = "Suntem toți zidiți de-a Sa mână," },
            new() { VerseNumber = 0, DisplayOrder = 4, Content = "Cântați, 'nălțați,", Label = "Refren", IsInline = true },
        ],
    };

    private async Task<ProfileItem> MineAsync()
    {
        await _vm.LoadAsync();
        _vm.Select(_vm.Styles[0]);
        await _vm.DuplicateCommand.ExecuteAsync(null);
        return _vm.Selected!;
    }

    [Fact]
    public async Task Undo_and_redo_walk_the_changes_of_a_look()
    {
        var mine = await MineAsync();
        var before = _vm.TextColor;

        _vm.TextColor = "#FFDD4B";
        await Task.Delay(800);   // a separate step from the next change
        _vm.BackgroundColor = "#14213D";

        _vm.UndoCommand.Execute(null);
        _vm.BackgroundColor.Should().NotBe("#14213D");
        _vm.TextColor.Should().Be("#FFDD4B");

        _vm.UndoCommand.Execute(null);
        _vm.TextColor.Should().Be(before);
        _vm.IsDirty.Should().BeFalse("back to what is saved");
        mine.IsDirty.Should().BeFalse();
        _vm.CanUndo.Should().BeFalse();

        _vm.RedoCommand.Execute(null);
        _vm.RedoCommand.Execute(null);
        _vm.TextColor.Should().Be("#FFDD4B");
        _vm.BackgroundColor.Should().Be("#14213D");
        _vm.IsDirty.Should().BeTrue();
    }

    [Fact]
    public async Task A_quick_run_of_changes_to_one_field_is_one_step()
    {
        await MineAsync();
        var before = _vm.LineHeight;

        _vm.LineHeight = 1.1;
        _vm.LineHeight = 1.05;
        _vm.LineHeight = 1.0;   // one slider drag

        _vm.UndoCommand.Execute(null);
        _vm.LineHeight.Should().Be(before);
    }

    [Fact]
    public async Task Revino_can_be_undone()
    {
        await MineAsync();
        _vm.TextColor = "#FFDD4B";

        _vm.RevertCommand.Execute(null);
        _vm.UndoCommand.Execute(null);

        _vm.TextColor.Should().Be("#FFDD4B");
        _vm.IsDirty.Should().BeTrue();
    }

    [Fact]
    public async Task The_styles_come_first_in_the_designs_order()
    {
        await _vm.LoadAsync();

        _vm.Styles.Select(s => s.Profile.Name).Should().Equal("PowerPoint", "Modern", "High Contrast", "OBS Stream", "Bright Room");
        _vm.Styles[0].Name.Should().Be(Strings.Get("preset.clasic"));
        _vm.Styles.Should().OnlyContain(s => s.IsBuiltIn && s.Thumb != null);
        _vm.Mine.Should().BeEmpty("the seeded database has no profiles of the user's");
    }

    [Fact]
    public async Task A_built_in_style_never_changes()
    {
        await _vm.LoadAsync();
        _vm.Select(_vm.Styles[0]);
        var before = _vm.Draft.FontWeight;

        _vm.Weight = "Bold";
        _vm.SafeTop = "20";

        _vm.IsReadOnly.Should().BeTrue();
        _vm.Draft.FontWeight.Should().Be(before);
        _vm.IsDirty.Should().BeFalse();
        _vm.CanSave.Should().BeFalse();
    }

    [Fact]
    public async Task Duplicating_a_style_gives_an_editable_copy_that_looks_like_it()
    {
        var clasic = (await _context.DisplayProfiles.SingleAsync(p => p.Name == "PowerPoint"));

        var copy = await MineAsync();

        copy.IsBuiltIn.Should().BeFalse();
        _vm.Mine.Should().ContainSingle().Which.Should().Be(copy);
        copy.Profile.Name.Should().Be(Strings.Format("settings.copyName", ("name", Strings.Get("preset.clasic"))));
        copy.Description.Should().Be(Strings.Format("profiles.basedOn", ("p", Strings.Get("preset.clasic"))));
        _vm.Draft.VerseNumberColor.Should().Be(clasic.VerseNumberColor);
        _vm.Draft.RefrainLabelItalic.Should().Be(clasic.RefrainLabelItalic);
        _vm.Draft.EndingSlideAutoCloseDuration.Should().Be(clasic.EndingSlideAutoCloseDuration);
        _vm.IsEditable.Should().BeTrue();
    }

    [Fact]
    public async Task Saving_puts_the_new_values_on_the_live_show()
    {
        var copy = await MineAsync();
        _vm.UseCommand.Execute(null);

        _vm.Weight = "Bold";
        _vm.IsDirty.Should().BeTrue();
        _vm.Selected!.IsDirty.Should().BeTrue();
        _live.ActiveProfile!.FontWeight.Should().NotBe("Bold", "the display keeps the saved profile until Salvează");

        await _vm.SaveCommand.ExecuteAsync(null);

        _vm.IsDirty.Should().BeFalse();
        (await new DisplayProfileService(_context).GetProfileByIdAsync(copy.Profile.Id))!.FontWeight.Should().Be("Bold");
        _live.ActiveProfile!.Id.Should().Be(copy.Profile.Id);
        _live.ActiveProfile.FontWeight.Should().Be("Bold");
        _vm.Status.Should().Be(Strings.Get("profiles.saved"));
    }

    [Fact]
    public async Task A_name_already_used_is_refused()
    {
        await MineAsync();

        _vm.NameText = "PowerPoint";

        _vm.NameError.Should().Be(Strings.Get("profiles.nameTaken"));
        await _vm.SaveCommand.ExecuteAsync(null);
        _vm.IsDirty.Should().BeTrue("nothing was saved");
    }

    [Fact]
    public async Task Revert_goes_back_to_what_is_saved()
    {
        await MineAsync();
        var saved = _vm.Draft.TextAlignment;

        _vm.Alignment = saved == "Center" ? "Left" : "Center";
        _vm.RevertCommand.Execute(null);

        _vm.Draft.TextAlignment.Should().Be(saved);
        _vm.IsDirty.Should().BeFalse();
    }

    [Fact]
    public async Task An_unsaved_draft_waits_while_another_profile_is_open()
    {
        var copy = await MineAsync();
        _vm.Weight = "SemiBold";

        _vm.Select(_vm.Styles[1]);
        _vm.Select(copy);

        _vm.Weight.Should().Be("SemiBold");
        _vm.IsDirty.Should().BeTrue();
    }

    [Fact]
    public async Task The_safe_area_is_edited_in_percent_of_the_screen()
    {
        await MineAsync();
        _vm.PreviewFourByThree = false;

        _vm.SafeTop = "7";
        _vm.SafeLeft = "7";

        _vm.Draft.MarginTop.Should().Be(76);
        _vm.Draft.MarginLeft.Should().Be(134);
        _vm.SafeArea.Top.Should().Be(76);
    }

    [Fact]
    public async Task The_stanza_number_choice_sets_the_renderers_fields()
    {
        await MineAsync();

        _vm.NumberStyle = _vm.NumberChoices.First(c => c.Value == "above");
        _vm.Draft.VerseNumberSeparateLine.Should().BeTrue();
        _vm.Draft.ShowVerseNumbers.Should().BeTrue();

        _vm.NumberStyle = _vm.NumberChoices.First(c => c.Value == "none");
        _vm.Draft.ShowVerseNumbers.Should().BeFalse();

        _vm.NumberStyle = _vm.NumberChoices.First(c => c.Value == "hangingBold");
        _vm.Draft.ShowVerseNumbers.Should().BeTrue();
        _vm.Draft.VerseNumberSeparateLine.Should().BeFalse();
        _vm.Draft.VerseNumberStyle.Should().Be("InlineBold");
    }

    [Fact]
    public async Task Deleting_the_profile_on_the_display_puts_Clasic_back()
    {
        var copy = await MineAsync();
        _vm.UseCommand.Execute(null);
        _live.ActiveProfile!.Id.Should().Be(copy.Profile.Id);

        _vm.AskDeleteCommand.Execute(null);
        await _vm.DeleteCommand.ExecuteAsync(null);

        _vm.Mine.Should().BeEmpty();
        _live.ActiveProfile!.Name.Should().Be("PowerPoint");
        _vm.Selected!.Profile.Name.Should().Be("PowerPoint");
    }

    [Fact]
    public async Task An_imported_profile_keeps_its_name_or_gets_a_number()
    {
        await _vm.LoadAsync();
        var json = await new DisplayProfileService(_context).ExportProfileAsync(_vm.Styles[1].Profile.Id);

        await _vm.ImportAsync(json);

        _vm.Selected!.Profile.Name.Should().Be("Modern (2)");
        _vm.Selected.IsBuiltIn.Should().BeFalse();
    }

    [Fact]
    public async Task The_preview_draws_the_draft_and_finds_each_kind_of_slide()
    {
        await MineAsync();

        _vm.ShowKindCommand.Execute("title");
        _vm.Preview!.ShowTitleSlide.Should().BeTrue();

        _vm.ShowKindCommand.Execute("stanza");
        _vm.Preview!.CurrentScreen.Should().HaveCount(2, "hymn 24's refrain shares its stanza's screen");

        _vm.FollowDeckSlides = false;
        _vm.ShowKindCommand.Execute("refrain");
        _vm.Preview!.CurrentScreen.Single().Label.Should().Be("Refren");

        _vm.EndSlide = false;
        _vm.ShowKindCommand.Execute("end");
        _vm.KindMissing.Should().BeTrue("this profile has no end slide");
    }
}
