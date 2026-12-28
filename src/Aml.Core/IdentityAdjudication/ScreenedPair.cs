using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;

namespace Aml.Core.IdentityAdjudication;

public sealed record ScreenedPair(ScreenedSubject Subject, SourceProfile Profile, IReadOnlyList<NewsItem> News, DateOnly? AsOf = null);
