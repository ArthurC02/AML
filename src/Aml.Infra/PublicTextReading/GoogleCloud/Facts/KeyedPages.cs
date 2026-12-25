using System.Buffers.Binary;
using System.Collections;
using System.Security.Cryptography;
using System.Text;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Facts;

/// <summary>The rows of name_key as read once, 12 bytes each, and 32 and a bit a document: sorted by a 64-bit hash of the key, so two
/// keys of one hash would at worst have a document read for nothing.</summary>
public sealed class KeyedPages
{
    private readonly record struct Digest(UInt128 High, UInt128 Low);

    private readonly ulong[] _hashes;
    private readonly int[] _rows;
    private readonly Digest[] _pages;
    private readonly BitArray _judgments;

    private KeyedPages(ulong[] hashes, int[] rows, Digest[] pages, BitArray judgments, int skipped)
    {
        Array.Sort(hashes, rows);
        (_hashes, _rows, _pages, _judgments, Skipped) = (hashes, rows, pages, judgments, skipped);
    }

    public int Rows => _rows.Length;

    /// <summary>The rows no name or document could be read from.</summary>
    public int Skipped { get; }

    public IReadOnlyList<PageId> Find(IEnumerable<string> keys, IReadOnlyCollection<DocumentSource> sources) =>
        [.. keys.Select(Hash).SelectMany(Matches).Distinct().Where(page => sources.Contains(SourceOf(page))).Select(page => Id(_pages[page]))];

    private DocumentSource SourceOf(int page) => _judgments[page] ? DocumentSource.Judgment : DocumentSource.WebPage;

    private IEnumerable<int> Matches(ulong hash)
    {
        // The least place not below the hash: every row of the hash follows it.
        var (from, to) = (0, _hashes.Length);
        while (from < to) (from, to) = _hashes[(from + to) / 2] < hash ? ((from + to) / 2 + 1, to) : (from, (from + to) / 2);
        for (; from < _hashes.Length && _hashes[from] == hash; from++) yield return _rows[from];
    }

    private static ulong Hash(string key) => BinaryPrimitives.ReadUInt64LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private static PageId Id(Digest digest)
    {
        Span<byte> bytes = stackalloc byte[SHA256.HashSizeInBytes];
        BinaryPrimitives.WriteUInt128BigEndian(bytes, digest.High);
        BinaryPrimitives.WriteUInt128BigEndian(bytes[16..], digest.Low);
        return PageId.Parse(Convert.ToHexStringLower(bytes));
    }

    internal sealed class Builder
    {
        private readonly List<ulong> _hashes = [];
        private readonly List<int> _rows = [];
        private readonly Dictionary<Digest, int> _pages = [];
        private readonly HashSet<int> _judgments = [];

        public int Skipped { get; set; }

        public void Add(string key, PageId pageId, DocumentSource source)
        {
            var bytes = Convert.FromHexString(pageId.ToString());
            var page = new Digest(BinaryPrimitives.ReadUInt128BigEndian(bytes), BinaryPrimitives.ReadUInt128BigEndian(bytes.AsSpan(16)));
            if (!_pages.TryGetValue(page, out var place)) _pages.Add(page, place = _pages.Count);
            if (source == DocumentSource.Judgment) _judgments.Add(place);
            _hashes.Add(Hash(key));
            _rows.Add(place);
        }

        public KeyedPages Build()
        {
            var pages = new Digest[_pages.Count];
            foreach (var (page, place) in _pages) pages[place] = page;
            var judgments = new BitArray(pages.Length);
            foreach (var place in _judgments) judgments[place] = true;
            return new([.. _hashes], [.. _rows], pages, judgments, Skipped);
        }
    }
}
