using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SDAHymns.Core.Data;
using SDAHymns.Core.Data.Models;

namespace SDAHymns.Core.Services;

/// <summary>
/// Service for managing display profiles (CRUD operations, import/export, active profile management)
/// </summary>
public class DisplayProfileService : IDisplayProfileService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static readonly JsonSerializerOptions CamelCaseJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly HymnsContext _context;
    private const string ActiveProfileIdKey = "ActiveDisplayProfileId";

    public DisplayProfileService(HymnsContext context)
    {
        _context = context;
    }

    // Reads never track (D23). The show holds this service, and so one database context, for the app's
    // whole life, and a tracked query hands back the instances it first read, even after another context
    // has saved new values. A look saved in the editor then never reached the projector until a restart,
    // and Personalizează copied the stale values.
    public async Task<List<DisplayProfile>> GetAllProfilesAsync()
    {
        return await _context.DisplayProfiles
            .AsNoTracking()
            .OrderByDescending(p => p.IsDefault)
            .ThenBy(p => p.Name)
            .ToListAsync();
    }

    public async Task<DisplayProfile?> GetProfileByIdAsync(int id)
    {
        return await _context.DisplayProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
    }

    public async Task<DisplayProfile> GetActiveProfileAsync()
    {
        // Try to get the active profile ID from AppSettings
        var setting = await _context.AppSettingsKeyValue
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == ActiveProfileIdKey);

        if (setting != null && int.TryParse(setting.Value, out int profileId))
        {
            var profile = await GetProfileByIdAsync(profileId);
            if (profile != null)
                return profile;
        }

        // Fallback to default profile
        var defaultProfile = await _context.DisplayProfiles
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.IsDefault);

        if (defaultProfile == null)
            throw new InvalidOperationException("No default display profile found in database");

        return defaultProfile;
    }

    public async Task<DisplayProfile> CreateProfileAsync(DisplayProfile profile)
    {
        profile.CreatedAt = DateTime.UtcNow;
        profile.UpdatedAt = DateTime.UtcNow;

        _context.DisplayProfiles.Add(profile);
        await _context.SaveChangesAsync();

        return profile;
    }

    public async Task<DisplayProfile> UpdateProfileAsync(DisplayProfile profile)
    {
        // Tracked, to write it: every value is set from the editor's copy below.
        var existing = await _context.DisplayProfiles.FindAsync(profile.Id);
        if (existing == null)
            throw new InvalidOperationException($"Profile with ID {profile.Id} not found");

        // Update all properties
        _context.Entry(existing).CurrentValues.SetValues(profile);
        existing.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return existing;
    }

    public async Task DeleteProfileAsync(int id)
    {
        var profile = await _context.DisplayProfiles.FindAsync(id);
        if (profile == null)
            throw new InvalidOperationException($"Profile with ID {id} not found");

        if (profile.IsSystemProfile)
            throw new InvalidOperationException("Cannot delete system profiles");

        _context.DisplayProfiles.Remove(profile);
        await _context.SaveChangesAsync();
    }

    public async Task SetActiveProfileAsync(int id)
    {
        var profile = await GetProfileByIdAsync(id);
        if (profile == null)
            throw new InvalidOperationException($"Profile with ID {id} not found");

        // Update or create the setting
        var setting = await _context.AppSettingsKeyValue
            .FirstOrDefaultAsync(s => s.Key == ActiveProfileIdKey);

        if (setting != null)
        {
            setting.Value = id.ToString();
            setting.UpdatedAt = DateTime.UtcNow;
        }
        else
        {
            setting = new AppSetting
            {
                Key = ActiveProfileIdKey,
                Value = id.ToString(),
                Description = "Currently active display profile ID",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            _context.AppSettingsKeyValue.Add(setting);
        }

        await _context.SaveChangesAsync();
    }

    public async Task<DisplayProfile> DuplicateProfileAsync(int id, string newName)
    {
        var source = await GetProfileByIdAsync(id);
        if (source == null)
            throw new InvalidOperationException($"Profile with ID {id} not found");

        // Every setting, including the ones added after this method was first written (fit,
        // captions, refrains, end slide...): a copy that drops them does not look like its source.
        var duplicate = new DisplayProfile();
        foreach (var property in typeof(DisplayProfile).GetProperties().Where(p => p.CanRead && p.CanWrite))
        {
            property.SetValue(duplicate, property.GetValue(source));
        }

        duplicate.Id = 0;
        duplicate.Name = newName;
        duplicate.IsDefault = false;
        duplicate.IsSystemProfile = false;

        return await CreateProfileAsync(duplicate);
    }

    public async Task<string> ExportProfileAsync(int id)
    {
        var profile = await GetProfileByIdAsync(id);
        if (profile == null)
            throw new InvalidOperationException($"Profile with ID {id} not found");

        return JsonSerializer.Serialize(profile, CamelCaseJsonOptions);
    }

    public async Task<DisplayProfile> ImportProfileAsync(string json)
    {
        var profile = JsonSerializer.Deserialize<DisplayProfile>(json, CamelCaseJsonOptions);
        if (profile == null)
            throw new InvalidOperationException("Failed to deserialize profile JSON");

        // Reset ID and system properties for imported profiles
        profile.Id = 0;
        profile.IsDefault = false;
        profile.IsSystemProfile = false;

        return await CreateProfileAsync(profile);
    }
}
