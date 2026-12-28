using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization;
using Aml.Infra.Cases.Txt;

namespace Aml.MatchEval;

internal static partial class PopulationWorld
{
    internal sealed record Settings(int Cases, int Profiles, int Seed, string Density, string? TablePath,
        JsonElement Config, Func<string, Gender?, double?> ScoreShare);

    internal static FunnelPopulation Build(Settings settings, out object? audit)
    {
        var (cases, profiles, _, density, tablePath, config, _) = settings;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cases);
        ArgumentOutOfRangeException.ThrowIfNegative(profiles);
        var table = FunnelData.LoadTable(tablePath);
        table["residences"] = JsonNode.Parse(config.GetProperty("residences").GetRawText());
        var sampler = density switch
        {
            "population" => new Sampler(table, config.GetProperty("tailSurnameCount").GetInt32()),
            "crowded" => null,
            _ => throw new ArgumentException("density must be population or crowded.")
        };
        var result = FunnelData.Generate(settings, table, sampler);
        audit = sampler?.Audit(result, settings);
        return result;
    }

    internal sealed record BackgroundTemplate(SourceProfile Profile, NewsItem? News)
    {
        internal static BackgroundTemplate For(string category)
        {
            var person = new WorldFields { Names = ["合成人名"] };
            var input = TxtCaseReader.ReadFiles(WorldExport.Files(new(person, [person], [true]), category));
            return new(input.Profiles.Values.Single(), input.NewsByProfileId.Values.SingleOrDefault() is [var item] ? item : null);
        }
    }

    internal static SourceProfile Background(WorldFields f, int index, BackgroundTemplate template, Dictionary<string, IReadOnlyList<NewsItem>> news)
    {
        var docs = BackgroundIdentifications(f);
        var id = index.ToString("D6", CultureInfo.InvariantCulture);
        var key = ProfileKey.Of(id).ToString();
        var text = f.Names[0] + f.Narrative;
        ProfileNotes? notes = null;
        if (template.News is { } article)
            news.Add(key, [article with { ProfileId = new(id), Text = article.Title + "\n" + text }]);
        else if (f.Narrative is not null)
            notes = new("Profile: " + text, key, [new("Profile", text)]);
        return new(ProfileKey.Of(key),
            f.Gender switch { "Male" => Gender.Male, "Female" => Gender.Female, _ => null }, f.Names,
            Array.ConvertAll(f.Dobs, ParseDob), Array.ConvertAll(f.Countries, MapCountry), WorldExport.HasTaiwanAddress(f.Address) ? ["TW"] : [], template.Profile.Categories, [],
            f.Employer is null && f.Title is null ? [] : [new(f.Title ?? "-", f.Employer ?? "", null)],
            [], template.Profile.OfficialList, BackgroundFindings(f), [], docs, f.Address is null ? [] : [f.Address],
            OtherIdentifiers: [], AllegationCountries: [], ResidenceCountries: [], Notes: notes);
    }

    private static PartialDate ParseDob(string date) => new(int.Parse(date.AsSpan(0, 4), CultureInfo.InvariantCulture),
        date.Length >= 7 ? int.Parse(date.AsSpan(5, 2), CultureInfo.InvariantCulture) : null,
        date.Length == 10 ? int.Parse(date.AsSpan(8, 2), CultureInfo.InvariantCulture) : null);

    private static string MapCountry(string country) =>
        SourceValues.Country(country) ?? throw new InvalidDataException("Unmapped generated country.");

    private static PartyIdentification[] BackgroundIdentifications(WorldFields f) =>
        f.DocNumber is null ? [] : [new PartyIdentification(f.DocType switch
        {
            "National ID" => "TW_NATIONAL_ID",
            "Resident Certificate" => "TW_RESIDENT_CERTIFICATE",
            "Passport" => "PASSPORT",
            _ => throw new InvalidDataException("Unmapped generated document.")
        }, f.DocNumber, MapCountry(f.DocCountry!))];

    private static IReadOnlyList<Finding> BackgroundFindings(WorldFields f)
    {
        var missingEmployer = Finding.Of("PLACEHOLDER_DASH", "職位.機構");
        return (f.Dobs.Length > 1, f.Title is not null && f.Employer is null) switch
        {
            (true, true) => [Finding.ProfileMultipleDob, missingEmployer],
            (true, false) => [Finding.ProfileMultipleDob],
            (false, true) => [missingEmployer],
            _ => []
        };
    }
}
