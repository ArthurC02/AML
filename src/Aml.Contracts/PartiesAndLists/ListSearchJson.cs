using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.PartiesAndLists.Retrieval;

namespace Aml.Contracts.PartiesAndLists;

public static class ListSearchJson
{
    extension(ListSearchSnapshot)
    {
        public static string Write(ListSearchSnapshot snapshot) => JsonSerializer.Serialize(snapshot, AmlJson.Options);

        public static ListSearchSnapshot Read(string json) =>
            JsonSerializer.Deserialize<ListSearchSnapshot>(json, AmlJson.Options) is { Candidates: not null } snapshot
                ? snapshot : throw new JsonException("Not a list search snapshot");
    }
}
