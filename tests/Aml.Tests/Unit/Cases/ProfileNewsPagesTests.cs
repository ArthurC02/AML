using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseInput), Rule = "screening-and-sources.md#attached-urls")]
public class ProfileNewsPagesTests
{
    private const string Name = "張文華", Host = "https://news.example.test", Indicted = "被告張文華涉嫌詐欺，遭臺北地檢署提起公訴。";

    private static readonly SourceProfile Fraud =
        new(ProfileKey.Of("DJ:1"), null, [Name], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    private static SourceProfile Profile(string id, params string?[] urls) =>
        Fraud with { ProfileKey = ProfileKey.Of("DJ:" + id), Sources = [.. urls.Select((url, i) => new SourceReference($"DJ:{id}#source-{i + 1}", "某報", url, null, null))] };

    private static CaseInput Input(params SourceProfile[] profiles) =>
        new(NamedOnDocument.Subject(Name), [.. profiles.Select(p => new CandidateRow(Name, p.ProfileKey.Id, null))], profiles.ToDictionary(p => p.ProfileKey.Id), new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);

    private static DocumentRecord Page(string url, string text, string? landed = null)
    {
        var id = DocumentId.Of(url);
        return NamedOnDocument.Document(text) with
        {
            DocumentId = id,
            Url = url,
            FinalUrl = landed ?? url,
            PublishedOn = new PartialDate(2026, 11, 19),
            PublishedOnSource = PublicationSource.Metadata,
            Persons = DocumentReadings.Read(new(id, text), null).Persons,
        };
    }

    [Fact]
    public void The_news_urls_of_a_case_are_those_of_its_adverse_media_profiles_canonical_and_once()
    {
        var pep = Profile("2", $"{Host}/pep") with { Categories = [new SourceCategory("Politically Exposed Person (PEP)", "")] };
        var found = Profile("3", $"{Host}/found");
        var input = Input(Profile("1", "https://News.Example.test/a?utm_source=x&id=7#top", null, "https://news.example.test:8080/b", $"{Host}/a?id=7"), pep, Profile("4", $"{Host}/a?id=7", $"{Host}/c"));

        var urls = (input with
        {
            Profiles = input.Profiles.Append(new(new("3"), found)).ToDictionary(),
            Retrieved = new ListSearchSnapshot(7, [new(new("3"), ProfileKey.Of("DJ:3"), Name, ProfileIndex.ExactAlias)]),
        }).ProfileNewsUrls();

        Assert.Equal([$"{Host}/a?id=7", $"{Host}/c", $"{Host}/found"], urls);
    }

    [Fact]
    public void The_news_of_a_profile_the_list_data_alone_excludes_is_not_asked_for_unless_another_profile_has_the_same_url()
    {
        var excluded = Profile("1", $"{Host}/a", $"{Host}/shared") with { DatesOfBirth = [new PartialDate(2001, 2, 3)] };
        var input = Input(excluded, Profile("2", $"{Host}/shared", $"{Host}/b"));

        Assert.Equal([$"{Host}/shared", $"{Host}/b"], input.NewsUrlsToRead(TestDates.AsOf, IdentityRules.Default));
        Assert.Equal([$"{Host}/a", $"{Host}/shared", $"{Host}/b"], input.ProfileNewsUrls());
    }

    [Fact]
    public void The_news_of_a_profile_that_is_the_customer_is_still_asked_for()
    {
        var passport = new PartyIdentification("PASSPORT", "P12345678", "TW");
        var input = Input(Profile("1", $"{Host}/a") with { Identifications = [passport] }) with { Subject = NamedOnDocument.Subject(Name) with { Identification = passport } };

        Assert.Equal(IdentityDecision.Match, Assert.Single(CaseAnalyzer.Analyze(input, TestDates.AsOf).Alerts).Identity.Decision);
        Assert.Equal([$"{Host}/a"], input.NewsUrlsToRead(TestDates.AsOf, IdentityRules.Default));
    }

    [Fact]
    public void A_page_read_from_a_profiles_url_is_that_profiles_news_and_no_candidate_of_its_own()
    {
        var input = Input(Profile("1", $"{Host}/a")) with { Documents = [Page($"{Host}/a", Indicted)] };

        var request = Assert.Single(CaseAnalyzer.NewsReadingRequests(input));
        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        var alert = Assert.Single(analysis.Alerts);
        var explained = Assert.Single(ExplanationBuilder.Build(input, analysis).Alerts);

        Assert.Equal(("1", Indicted, Name, (PartialDate?)new PartialDate(2026, 11, 19), false),
            (request.ReadingKey, Assert.Single(request.Texts), Assert.Single(request.Names), Assert.Single(request.PublishedOn!), request.DigestOnly));
        Assert.Equal(("DJ:1", LegalStage.Indicted), (alert.Profile.ProfileKey.ToString(), Assert.Single(alert.Conditions).LegalStage));
        Assert.Null(analysis.Documents);
        Assert.Equal([("S1", "DJ:1#source-1", $"{Host}/a", "PROFILE_RECORD"), ("S2", DocumentId.Of($"{Host}/a").ToString(), $"{Host}/a", "LEGAL_STAGE")],
            explained.Sources.Select(s => (s.Ref, s.Id, s.Url, s.UsedFor)));
        Assert.Equal("S2", Assert.Single(explained.NewsDigests).SourceRef);
    }

    [Fact]
    public void A_page_of_no_profile_stays_a_candidate_beside_a_profile_whose_own_page_was_not_read()
    {
        var other = Page($"{Host}/other", Indicted);
        var input = Input(Profile("1", $"{Host}/a")) with { Documents = [other] };

        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf);

        Assert.Equal([("DJ:1", LegalStage.Unknown), ($"WEB:{other.DocumentId}-1", LegalStage.Indicted)], analysis.Alerts.Select(a => (a.Profile.ProfileKey.ToString(), a.Conditions[0].LegalStage)));
        Assert.Equal([other.DocumentId], analysis.Documents!.Select(d => d.DocumentId));
    }

    [Fact]
    public void A_page_of_a_profile_that_takes_no_news_reading_is_not_its_news()
    {
        var pep = Profile("1", $"{Host}/a") with { Categories = [new SourceCategory("Politically Exposed Person (PEP)", "")] };
        var input = Input(pep) with { Documents = [Page($"{Host}/a", Indicted)] };

        Assert.Empty(input.NewsOf(pep.ProfileKey));
        Assert.Equal([DocumentId.Of($"{Host}/a")], input.ScreenedDocuments()!.Select(d => d.DocumentId));
    }

    private const string NamesakeBorn = "張文華（1999年5月20日出生）涉嫌詐欺，遭臺北地檢署提起公訴。", NamesakeAged = "張文華（23歲）涉嫌詐欺，遭臺北地檢署提起公訴。";

    [Theory]
    [InlineData(NamesakeBorn, "/a", "/")]
    [InlineData(NamesakeAged, "/a", "/")]
    [InlineData(NamesakeBorn, "/news?cat=1%26id=7", "/news?cat=1&id=7")]
    [InlineData(NamesakeBorn, "/news?id=4&id=7", "/news?id=7&id=4")]
    [InlineData(NamesakeBorn, "/story/a%2Fb", "/story/a/b")]
    public void Another_page_in_place_of_the_article_is_no_evidence_and_is_said_by_its_own_code(string text, string asked, string landed)
    {
        var input = Input(Profile("1", Host + asked)) with
        {
            Documents = [Page(Host + asked, text, Host + landed)],
            RequestedDocuments = [new(DocumentId.Of(Host + asked), DocumentStatus.Read, DocumentOutcome.Pinned)],
        };

        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        var alert = Assert.Single(analysis.Alerts);

        Assert.Equal((IdentityDecision.Review, LegalStage.Unknown, null), (alert.Identity.Decision, Assert.Single(alert.Conditions).LegalStage, analysis.Documents));
        Assert.Empty(input.NewsOf(ProfileKey.Of("DJ:1")));
        Assert.Equal([new(DocumentId.Of(Host + asked), DocumentStatus.Read, DocumentOutcome.NotTheArticle)], analysis.RequestedDocuments!);
        Assert.Equal(1, analysis.DocumentsNotRead());
    }

    [Fact]
    public void Each_profile_of_one_url_is_read_by_its_own_names_and_an_article_naming_neither_gives_no_stage()
    {
        const string third = "李國強涉嫌詐欺，遭臺北地檢署提起公訴。";
        var other = Profile("2", $"{Host}/a") with { Names = ["陳志明"] };
        CaseInput With(string text) => Input(Profile("1", $"{Host}/a"), other) with { Documents = [Page($"{Host}/a", text)] };
        IEnumerable<LegalStage> Stages(string text) => CaseAnalyzer.Analyze(With(text), TestDates.AsOf).Alerts.Select(a => Assert.Single(a.Conditions).LegalStage);

        Assert.Equal([LegalStage.Unknown, LegalStage.Unknown], Stages(third));
        Assert.Equal([LegalStage.Indicted, LegalStage.Unknown], Stages(Indicted));
        Assert.Equal([("1#not-naming", true), ("2#not-naming", true)], CaseAnalyzer.NewsReadingRequests(With(third)).Select(r => (r.ReadingKey, r.DigestOnly)));
    }

    [Fact]
    public void An_article_that_does_not_name_the_profile_stays_its_news_and_digest_with_no_event_of_his_and_no_stated_value()
    {
        const string text = "男子（1999年5月20日出生、23歲）涉嫌詐欺，遭臺北地檢署提起公訴。";
        var input = Input(Profile("1", $"{Host}/a", $"{Host}/b")) with { Documents = [Page($"{Host}/a", text), Page($"{Host}/b", Indicted)] };

        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        var explained = Assert.Single(ExplanationBuilder.Build(input, analysis).Alerts);

        Assert.Equal([$"{Host}/b", $"{Host}/a"], input.NewsOf(ProfileKey.Of("DJ:1")).Select(n => n.Url));
        Assert.Equal([$"{Host}/b"], Assert.Single(CaseAnalyzer.StageReadingRequests(input)).Texts.Select(t => t == Indicted ? $"{Host}/b" : t));
        Assert.Equal([("S3", $"{Host}/b", "LEGAL_STAGE"), ("S4", $"{Host}/a", "CONTEXT")], explained.Sources.Skip(2).Select(s => (s.Ref, s.Url, s.UsedFor)));
        Assert.Equal(["S3", "S4"], explained.NewsDigests.Select(d => d.SourceRef));
        Assert.All(explained.NewsDigests[1].Events, e => Assert.NotEqual(NewsMatch.ProfileName, e.ActorMatch));
        Assert.NotEmpty(explained.NewsDigests[1].Events);
        Assert.DoesNotContain(analysis.Alerts[0].Identity.Evidence.Keys, g => g is EvidenceGroup.StatedAge or EvidenceGroup.StatedBirthDate);
    }

    [Theory]
    [InlineData(null, UnreadNews.Pending, UnreadNews.Pending)]
    [InlineData(UnreadNews.WaitOver, UnreadNews.Pending, UnreadNews.Pending)]
    [InlineData(UnreadNews.Pending, UnreadNews.WaitOver, UnreadNews.Pending)]
    [InlineData(UnreadNews.WaitOver, null, UnreadNews.WaitOver)]
    public void Each_article_of_a_profile_says_for_itself_whether_it_was_read_and_one_still_to_come_holds_the_wait(UnreadNews? naming, UnreadNews? other, UnreadNews expected)
    {
        var input = Input(Profile("1", $"{Host}/a", $"{Host}/b")) with { Documents = [Page($"{Host}/a", "男子涉嫌詐欺，遭臺北地檢署提起公訴。"), Page($"{Host}/b", Indicted)] };
        var states = new Dictionary<string, UnreadNews?> { ["1"] = naming, ["1#not-naming"] = other };
        var made = CaseAnalyzer.NewsReadingRequests(input).ToDictionary(r => r.ReadingKey, r => states[r.ReadingKey] is { } unread
            ? NewsReading.NotRead(r, unread) : new NewsReading(null, [.. r.Texts.Select(text => NewsDigests.ReadDigest(new(text), r.Names))]));

        var explanation = ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf), CaseNews.Digests(input, made));

        Assert.Equal([naming, other], Assert.Single(explanation.Alerts).NewsDigests.Select(d => d.NotRead));
        Assert.All(explanation.Alerts[0].NewsDigests, d => Assert.Equal(d.NotRead is null, d.Events.Count > 0));
        Assert.Equal(expected, explanation.NewsNotRead());
    }

    [Theory]
    [InlineData($"{Host}/a", "https://global.factiva.com/login")]
    [InlineData("https://global.factiva.com/a", "https://global.factiva.com/a")]
    public void A_page_behind_a_login_is_not_read_whoever_named_it_and_wherever_it_was_pinned(string url, string landed)
    {
        var page = Page(url, Indicted, landed);
        var notRead = new RequestedDocument(DocumentId.Of(url), DocumentStatus.Read, DocumentOutcome.DocumentNotRead);

        Assert.All(new[] { Input(Profile("1", url)), Input() }, input =>
        {
            var analysis = CaseAnalyzer.Analyze(input with { Documents = [page] }, TestDates.AsOf);

            Assert.Equal([notRead], analysis.RequestedDocuments!);
            Assert.Null(analysis.Documents);
            Assert.All(analysis.Alerts, a => Assert.Equal(LegalStage.Unknown, a.Conditions[0].LegalStage));
        });
        Assert.Empty((Input(Profile("1", url)) with { Documents = [page] }).NewsOf(ProfileKey.Of("DJ:1")));
    }

    [Fact]
    public void An_article_attached_as_text_under_the_same_url_stays_the_text_and_counts_once()
    {
        var attached = new NewsItem("N1", "標題", "某報", null, "張文華遭起訴。", $"{Host}/a#top");
        var input = Input(Profile("1", $"{Host}/a", $"{Host}/b")) with
        {
            NewsByProfileId = new Dictionary<ProfileId, IReadOnlyList<NewsItem>> { [new("1")] = [attached] },
            Documents = [Page($"{Host}/a", Indicted), Page($"{Host}/b", Indicted)],
        };

        Assert.Equal([$"{Host}/b"], input.ProfileNewsUrls());
        Assert.Equal(["N1", DocumentId.Of($"{Host}/b").ToString()], input.NewsOf(ProfileKey.Of("DJ:1")).Select(n => n.ItemId));
    }
}
