using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Tests.Unit.PublicTextReading;

internal static class NewsModelInputs
{
    internal const string Suspect = "PER-Suspect";

    internal static Dictionary<string, string> Suspects(params string[] names) => names.ToDictionary(n => n, _ => Suspect);

    internal static NewsModelReadout Read(string text, Dictionary<string, string> roles, params (string, string, string, float)[] events) =>
        NewsModelReading.Read(text, ["王大明"], new FakeNewsModel(roles, events) { Fits = false });

    internal static List<NewsEventType> Steps(this NewsModelReadout readout, string name) =>
        [.. readout.Entities.Single(e => e.Name == name).Events.Select(v => v.Type).Order()];
}
