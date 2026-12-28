using System.Buffers.Binary;
using System.Collections;
using System.Security.Cryptography;
using System.Text;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Facts;

public sealed class KeyedDocuments
{
    internal readonly record struct Digest(UInt128 High, UInt128 Low);

    private readonly ulong[] _hashes;
    private readonly int[] _rows;
    private readonly Digest[] _documents;
    private readonly BitArray _judgments;

    private KeyedDocuments(Builder read)
    {
        (_hashes, _rows, Skipped) = ([.. read.Hashes], [.. read.Rows], read.Skipped);
        Array.Sort(_hashes, _rows);
        _documents = new Digest[read.Documents.Count];
        foreach (var (document, place) in read.Documents) _documents[place] = document;
        _judgments = new BitArray(_documents.Length);
        foreach (var place in read.Judgments) _judgments[place] = true;
    }

    public int Rows => _rows.Length;

    public int Skipped { get; }

    public IReadOnlyList<DocumentId> Find(IEnumerable<string> keys, IReadOnlyCollection<DocumentSource> sources) =>
        [.. keys.Select(Hash).SelectMany(Matches).Distinct().Where(document => sources.Contains(SourceOf(document))).Select(document => Id(_documents[document]))];

    private DocumentSource SourceOf(int document) => _judgments[document] ? DocumentSource.Judgment : DocumentSource.WebPage;

    private IEnumerable<int> Matches(ulong hash)
    {
        var (from, to) = (0, _hashes.Length);
        while (from < to) (from, to) = _hashes[(from + to) / 2] < hash ? ((from + to) / 2 + 1, to) : (from, (from + to) / 2);
        for (; from < _hashes.Length && _hashes[from] == hash; from++) yield return _rows[from];
    }

    private static ulong Hash(string key) => BinaryPrimitives.ReadUInt64LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private static DocumentId Id(Digest digest)
    {
        Span<byte> bytes = stackalloc byte[SHA256.HashSizeInBytes];
        BinaryPrimitives.WriteUInt128BigEndian(bytes, digest.High);
        BinaryPrimitives.WriteUInt128BigEndian(bytes[16..], digest.Low);
        return DocumentId.Parse(Convert.ToHexStringLower(bytes));
    }

    internal sealed class Builder
    {
        internal List<ulong> Hashes { get; } = [];
        internal List<int> Rows { get; } = [];
        internal Dictionary<Digest, int> Documents { get; } = [];
        internal HashSet<int> Judgments { get; } = [];

        public int Skipped { get; set; }

        public void Add(string key, DocumentId documentId, DocumentSource source)
        {
            var bytes = Convert.FromHexString(documentId.ToString());
            var document = new Digest(BinaryPrimitives.ReadUInt128BigEndian(bytes), BinaryPrimitives.ReadUInt128BigEndian(bytes.AsSpan(16)));
            if (!Documents.TryGetValue(document, out var place)) Documents.Add(document, place = Documents.Count);
            if (source == DocumentSource.Judgment) Judgments.Add(place);
            Hashes.Add(Hash(key));
            Rows.Add(place);
        }

        public KeyedDocuments Build() => new(this);
    }
}
