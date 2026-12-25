using System.Buffers.Binary;
using System.Collections;
using System.Security.Cryptography;
using System.Text;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Facts;

public sealed class KeyedDocuments
{
    private readonly record struct Digest(UInt128 High, UInt128 Low);

    private readonly ulong[] _hashes;
    private readonly int[] _rows;
    private readonly Digest[] _documents;
    private readonly BitArray _judgments;

    private KeyedDocuments(ulong[] hashes, int[] rows, Digest[] documents, BitArray judgments, int skipped)
    {
        Array.Sort(hashes, rows);
        (_hashes, _rows, _documents, _judgments, Skipped) = (hashes, rows, documents, judgments, skipped);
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
        private readonly List<ulong> _hashes = [];
        private readonly List<int> _rows = [];
        private readonly Dictionary<Digest, int> _documents = [];
        private readonly HashSet<int> _judgments = [];

        public int Skipped { get; set; }

        public void Add(string key, DocumentId documentId, DocumentSource source)
        {
            var bytes = Convert.FromHexString(documentId.ToString());
            var document = new Digest(BinaryPrimitives.ReadUInt128BigEndian(bytes), BinaryPrimitives.ReadUInt128BigEndian(bytes.AsSpan(16)));
            if (!_documents.TryGetValue(document, out var place)) _documents.Add(document, place = _documents.Count);
            if (source == DocumentSource.Judgment) _judgments.Add(place);
            _hashes.Add(Hash(key));
            _rows.Add(place);
        }

        public KeyedDocuments Build()
        {
            var documents = new Digest[_documents.Count];
            foreach (var (document, place) in _documents) documents[place] = document;
            var judgments = new BitArray(documents.Length);
            foreach (var place in _judgments) judgments[place] = true;
            return new([.. _hashes], [.. _rows], documents, judgments, Skipped);
        }
    }
}
