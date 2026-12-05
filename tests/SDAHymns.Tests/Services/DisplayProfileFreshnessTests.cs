using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using SDAHymns.Core.Data;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Services;
using Xunit;

namespace SDAHymns.Tests.Services;

/// <summary>
/// D23: the show keeps one profile service (one database context) for the app's life; the look editor
/// saves through another. What the editor saves must reach the show at once.
/// </summary>
public class DisplayProfileFreshnessTests
{
    private static HymnsContext Context(string name) =>
        new(new DbContextOptionsBuilder<HymnsContext>().UseInMemoryDatabase(name).Options);

    private static async Task<(DisplayProfileService Show, Func<DisplayProfileService> Editor, int CopyId)> SetUp()
    {
        var name = Guid.NewGuid().ToString();
        using (var seed = Context(name))
        {
            seed.DisplayProfiles.Add(new DisplayProfile { Id = 7, Name = "PowerPoint", IsDefault = true, MarginLeft = 120, MarginTop = 80 });
            seed.DisplayProfiles.Add(new DisplayProfile { Id = 10, Name = "Clasic (copy)", MarginLeft = 120, MarginTop = 80 });
            await seed.SaveChangesAsync();
        }

        var show = new DisplayProfileService(Context(name));
        await show.SetActiveProfileAsync(10);
        return (show, () => new DisplayProfileService(Context(name)), 10);
    }

    [Fact]
    public async Task A_look_saved_in_the_editor_reaches_the_show()
    {
        var (show, editor, id) = await SetUp();
        (await show.GetAllProfilesAsync()).Single(p => p.Id == id).MarginLeft.Should().Be(120); // the show has read it once

        var draft = (await editor().GetProfileByIdAsync(id))!;
        draft.MarginLeft = 0;
        draft.MarginTop = 0;
        draft.TitleNumberSeparateLine = true;
        await editor().UpdateProfileAsync(draft);

        var active = await show.GetActiveProfileAsync();
        active.MarginLeft.Should().Be(0);
        active.MarginTop.Should().Be(0);
        active.TitleNumberSeparateLine.Should().BeTrue();
        (await show.GetAllProfilesAsync()).Single(p => p.Id == id).MarginLeft.Should().Be(0);
    }

    [Fact]
    public async Task A_copy_made_after_an_edit_copies_the_saved_values()
    {
        var (show, editor, id) = await SetUp();
        await show.GetAllProfilesAsync();

        var draft = (await editor().GetProfileByIdAsync(id))!;
        draft.MarginLeft = 0;
        await editor().UpdateProfileAsync(draft);

        var copy = await show.DuplicateProfileAsync(id, "Clasic (copy) (copy)");
        copy.MarginLeft.Should().Be(0);
    }

    [Fact]
    public async Task Saving_twice_through_the_same_service_keeps_the_second_save()
    {
        var (_, editor, id) = await SetUp();
        var service = editor();

        var first = (await service.GetProfileByIdAsync(id))!;
        first.MarginLeft = 10;
        await service.UpdateProfileAsync(first);
        var second = (await service.GetProfileByIdAsync(id))!;
        second.MarginLeft = 20;
        await service.UpdateProfileAsync(second);

        (await editor().GetProfileByIdAsync(id))!.MarginLeft.Should().Be(20);
    }
}
