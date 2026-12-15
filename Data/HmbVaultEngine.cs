using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace SanctuaryServer.Data;

public sealed class HmbRecord
{
    public ulong Id { get; set; }
    public string ConceptName { get; set; } = "";
    public string TextContent { get; set; } = "";
    public string Category { get; set; } = "EPISODIC";
    public float Weight { get; set; } = 0.90f;
    public float EmotionalSalience { get; set; } = 0.90f;
    public long TimestampUs { get; set; }
    public ulong AccessCount { get; set; }
    public float[] Embedding { get; set; } = Array.Empty<float>();
}

public sealed record HmbSearchHit(HmbRecord Anchor, double Score, double Similarity);

public sealed record HmbVaultStats(
    string VaultPath,
    string Format,
    int EmbeddingDim,
    int TotalRecords,
    int CognitiveAnchorCount,
    long BinaryBytes,
    Dictionary<string, int> PartitionCounts);

/// <summary>
/// Pure C# 64-bit Hierarchical Memory Buffer (.hmb) Engine — 100% binary-compatible
/// with HAVENMEM v2 (0x00020000) used by haven-cpp, haven-server-cs, and hmb-core.js.
/// Zero external dependencies, atomic crash-safe persistence, 128-dim semantic vector search.
/// </summary>
public sealed class HmbVaultEngine
{
    public const string HmbMagic = "HAVENMEM";
    public const uint HmbVersion = 0x00020000u;
    public const int HeaderSize = 136;
    public const int RecordSize = 84;
    public const int DefaultEmbeddingDim = 128;

    private const ulong FnvOffset64 = 14695981039346656037UL;
    private const ulong FnvPrime64 = 1099511628211UL;

    private static readonly Regex WordSplitRegex = new(@"\W+", RegexOptions.Compiled);

    private readonly ReaderWriterLockSlim _rw = new(LockRecursionPolicy.NoRecursion);
    private readonly List<HmbRecord> _records = new();
    private ulong _nextId = 1001UL;
    private ulong _createdAtUs;

    public int EmbeddingDim { get; private set; } = DefaultEmbeddingDim;
    public string VaultPath { get; }

    public static readonly HashSet<string> CognitiveCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "CORE_IDENTITY", "EPISODIC", "SEMANTIC", "EMOTIONAL"
    };

    public HmbVaultEngine(string vaultPath, int embeddingDim = DefaultEmbeddingDim)
    {
        VaultPath = Path.GetFullPath(vaultPath);
        EmbeddingDim = embeddingDim;
        _createdAtUs = NowMicroseconds();

        var dir = Path.GetDirectoryName(VaultPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        if (File.Exists(VaultPath))
            LoadFromDisk();
    }

    public static ulong NowMicroseconds() =>
        (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1000UL;

    public static ulong Fnv1aHash64(string text)
    {
        ulong hash = FnvOffset64;
        var bytes = Encoding.UTF8.GetBytes(text ?? "");
        for (int i = 0; i < bytes.Length; i++)
        {
            hash ^= bytes[i];
            hash *= FnvPrime64;
        }
        return hash;
    }

    public static string NormalizeCognitiveCategory(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "EPISODIC";
        var upper = raw.Trim().ToUpperInvariant().Replace('-', '_').Replace(' ', '_');
        return upper switch
        {
            "CORE_IDENTITY" or "CORE" or "IDENTITY" or "PERSONA" or "SOVEREIGN" => "CORE_IDENTITY",
            "SEMANTIC" or "FACT" or "FACTS" or "KNOWLEDGE" or "LORE" or "PREFERENCE" or "BOUNDARY" => "SEMANTIC",
            "EMOTIONAL" or "SENTIMENT" or "FEELING" or "RELATIONSHIP" or "MOOD" or "IMPORTANT" => "EMOTIONAL",
            "EPISODIC" or "EVENT" or "INTERACTION" or "CHAT" or "MILESTONE" or "GENERAL" => "EPISODIC",
            _ => upper
        };
    }

    public static float[] CreateSemanticVector(string text, int dim = DefaultEmbeddingDim)
    {
        var vec = new float[dim];
        if (string.IsNullOrWhiteSpace(text)) return vec;

        var normalized = text.ToLowerInvariant().Trim();
        var words = WordSplitRegex.Split(normalized);

        for (int i = 0; i < words.Length; i++)
        {
            var word = words[i];
            if (word.Length == 0) continue;

            int wHash = (int)(Fnv1aHash64(word) % (ulong)dim);
            float sign = (Fnv1aHash64(word + ":sign") & 1UL) == 0UL ? 1f : -1f;
            vec[wHash] += 1.5f * sign;

            for (int c = 0; c <= word.Length - 3; c++)
            {
                var tri = word.Substring(c, 3);
                int tHash = (int)(Fnv1aHash64(tri) % (ulong)dim);
                vec[tHash] += 0.8f;
            }
        }

        double phase = (double)(Fnv1aHash64(normalized) % 1000UL) * 0.001;
        for (int i = 0; i < dim; i++)
        {
            vec[i] += (float)(Math.Sin(i * 0.05 + phase) * 0.25);
        }

        double norm = 0;
        for (int i = 0; i < dim; i++) norm += (double)vec[i] * vec[i];
        norm = Math.Sqrt(norm);
        if (norm > 1e-9)
        {
            float inv = (float)(1.0 / norm);
            for (int i = 0; i < dim; i++) vec[i] *= inv;
        }

        return vec;
    }

    public static double CosineSimilarity(float[] a, float[] b)
    {
        int dim = Math.Min(a.Length, b.Length);
        if (dim == 0) return 0;
        double dot = 0, normA = 0, normB = 0;
        for (int i = 0; i < dim; i++)
        {
            double va = a[i];
            double vb = b[i];
            dot += va * vb;
            normA += va * va;
            normB += vb * vb;
        }
        if (normA <= 1e-9 || normB <= 1e-9) return 0;
        return dot / (Math.Sqrt(normA) * Math.Sqrt(normB));
    }

    public HmbRecord AddRecord(
        string category,
        string conceptName,
        string textContent,
        float? weight = null,
        float? emotionalSalience = null,
        bool computeVector = true,
        bool persist = true)
    {
        _rw.EnterWriteLock();
        try
        {
            var rec = BuildRecordInternal(category, conceptName, textContent, weight, emotionalSalience, computeVector);
            _records.Add(rec);
            if (persist) SaveToDiskUnsafe();
            return rec;
        }
        finally { _rw.ExitWriteLock(); }
    }

    public HmbRecord UpsertByCategoryAndConcept(
        string category,
        string conceptName,
        string textContent,
        float? weight = null,
        float? emotionalSalience = null,
        bool computeVector = false,
        bool persist = true)
    {
        _rw.EnterWriteLock();
        try
        {
            var existing = _records.FirstOrDefault(r =>
                string.Equals(r.Category, category, StringComparison.Ordinal) &&
                string.Equals(r.ConceptName, conceptName, StringComparison.Ordinal));

            if (existing != null)
            {
                existing.TextContent = textContent;
                existing.TimestampUs = (long)NowMicroseconds();
                if (weight.HasValue) existing.Weight = weight.Value;
                if (emotionalSalience.HasValue) existing.EmotionalSalience = emotionalSalience.Value;
                if (computeVector)
                    existing.Embedding = CreateSemanticVector($"{conceptName} {textContent}", EmbeddingDim);
                if (persist) SaveToDiskUnsafe();
                return existing;
            }

            var rec = BuildRecordInternal(category, conceptName, textContent, weight, emotionalSalience, computeVector);
            _records.Add(rec);
            if (persist) SaveToDiskUnsafe();
            return rec;
        }
        finally { _rw.ExitWriteLock(); }
    }

    public bool UpdateContentById(ulong id, string newContent, bool recomputeVector = false)
    {
        _rw.EnterWriteLock();
        try
        {
            var rec = _records.FirstOrDefault(r => r.Id == id);
            if (rec == null) return false;
            rec.TextContent = newContent;
            rec.TimestampUs = (long)NowMicroseconds();
            if (recomputeVector)
                rec.Embedding = CreateSemanticVector($"{rec.ConceptName} {newContent}", EmbeddingDim);
            SaveToDiskUnsafe();
            return true;
        }
        finally { _rw.ExitWriteLock(); }
    }

    public bool RemoveById(ulong id)
    {
        _rw.EnterWriteLock();
        try
        {
            int removed = _records.RemoveAll(r => r.Id == id);
            if (removed > 0) SaveToDiskUnsafe();
            return removed > 0;
        }
        finally { _rw.ExitWriteLock(); }
    }

    public int RemoveWhere(Predicate<HmbRecord> predicate, bool persist = true)
    {
        _rw.EnterWriteLock();
        try
        {
            int removed = _records.RemoveAll(predicate);
            if (removed > 0 && persist) SaveToDiskUnsafe();
            return removed;
        }
        finally { _rw.ExitWriteLock(); }
    }

    public void BatchWrite(Action<HmbBatchWriter> action)
    {
        _rw.EnterWriteLock();
        try
        {
            var writer = new HmbBatchWriter(this);
            action(writer);
            SaveToDiskUnsafe();
        }
        finally { _rw.ExitWriteLock(); }
    }

    public sealed class HmbBatchWriter
    {
        private readonly HmbVaultEngine _engine;
        internal HmbBatchWriter(HmbVaultEngine engine) => _engine = engine;

        public HmbRecord Upsert(string category, string conceptName, string textContent, bool computeVector = false)
        {
            var existing = _engine._records.FirstOrDefault(r =>
                string.Equals(r.Category, category, StringComparison.Ordinal) &&
                string.Equals(r.ConceptName, conceptName, StringComparison.Ordinal));
            if (existing != null)
            {
                existing.TextContent = textContent;
                existing.TimestampUs = (long)NowMicroseconds();
                if (computeVector)
                    existing.Embedding = CreateSemanticVector($"{conceptName} {textContent}", _engine.EmbeddingDim);
                return existing;
            }
            var rec = _engine.BuildRecordInternal(category, conceptName, textContent, null, null, computeVector);
            _engine._records.Add(rec);
            return rec;
        }

        public HmbRecord Add(string category, string conceptName, string textContent, bool computeVector = false)
        {
            var rec = _engine.BuildRecordInternal(category, conceptName, textContent, null, null, computeVector);
            _engine._records.Add(rec);
            return rec;
        }
    }

    public List<HmbRecord> Query(Func<HmbRecord, bool> predicate)
    {
        _rw.EnterReadLock();
        try { return _records.Where(predicate).ToList(); }
        finally { _rw.ExitReadLock(); }
    }

    public HmbRecord? FindFirst(Func<HmbRecord, bool> predicate)
    {
        _rw.EnterReadLock();
        try { return _records.FirstOrDefault(predicate); }
        finally { _rw.ExitReadLock(); }
    }

    public List<HmbSearchHit> SearchCognitiveTopK(
        string query,
        string? conceptPrefix = null,
        int topK = 6,
        double minSimilarity = 0.08)
    {
        var queryVec = CreateSemanticVector(query, EmbeddingDim);
        var scored = new List<HmbSearchHit>();

        _rw.EnterUpgradeableReadLock();
        try
        {
            foreach (var r in _records)
            {
                if (!CognitiveCategories.Contains(r.Category)) continue;
                if (!string.IsNullOrEmpty(conceptPrefix) &&
                    !r.ConceptName.StartsWith(conceptPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (r.Embedding.Length == 0) continue;

                double sim = CosineSimilarity(queryVec, r.Embedding);
                double score = sim * r.Weight * (0.8 + 0.2 * r.EmotionalSalience);
                if (score >= minSimilarity)
                    scored.Add(new HmbSearchHit(r, score, sim));
            }

            scored.Sort((a, b) => b.Score.CompareTo(a.Score));
            var results = scored.Take(topK).ToList();

            if (results.Count > 0)
            {
                _rw.EnterWriteLock();
                try
                {
                    foreach (var hit in results) hit.Anchor.AccessCount++;
                }
                finally { _rw.ExitWriteLock(); }
            }

            return results;
        }
        finally { _rw.ExitUpgradeableReadLock(); }
    }

    public HmbVaultStats GetStats()
    {
        _rw.EnterReadLock();
        try
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int cogCount = 0;
            foreach (var r in _records)
            {
                counts[r.Category] = counts.TryGetValue(r.Category, out var c) ? c + 1 : 1;
                if (CognitiveCategories.Contains(r.Category)) cogCount++;
            }
            long bytes = File.Exists(VaultPath) ? new FileInfo(VaultPath).Length : 0L;
            return new HmbVaultStats(VaultPath, "HAVENMEM-64bit-v2", EmbeddingDim, _records.Count, cogCount, bytes, counts);
        }
        finally { _rw.ExitReadLock(); }
    }

    public void Flush()
    {
        _rw.EnterWriteLock();
        try { SaveToDiskUnsafe(); }
        finally { _rw.ExitWriteLock(); }
    }

    private HmbRecord BuildRecordInternal(
        string category,
        string conceptName,
        string textContent,
        float? weight,
        float? emotionalSalience,
        bool computeVector)
    {
        ulong id = _nextId++;
        var cat = string.IsNullOrWhiteSpace(category) ? "EPISODIC" : category.Trim();

        float defaultW = cat switch
        {
            "CORE_IDENTITY" => 1.0f,
            "SEMANTIC" => 0.95f,
            "EMOTIONAL" => 0.92f,
            "EPISODIC" => 0.88f,
            _ => 0.90f
        };
        float defaultE = cat switch
        {
            "CORE_IDENTITY" => 1.0f,
            "EMOTIONAL" => 0.98f,
            "EPISODIC" => 0.90f,
            _ => 0.85f
        };

        return new HmbRecord
        {
            Id = id,
            ConceptName = conceptName ?? "",
            TextContent = textContent ?? "",
            Category = cat,
            Weight = weight ?? defaultW,
            EmotionalSalience = emotionalSalience ?? defaultE,
            TimestampUs = (long)NowMicroseconds(),
            AccessCount = 0UL,
            Embedding = computeVector
                ? CreateSemanticVector($"{conceptName} {textContent}", EmbeddingDim)
                : new float[EmbeddingDim]
        };
    }

    private void LoadFromDisk()
    {
        _rw.EnterWriteLock();
        try
        {
            var data = File.ReadAllBytes(VaultPath);
            if (data.Length < HeaderSize) return;

            var magic = Encoding.ASCII.GetString(data, 0, 8);
            if (magic != HmbMagic) return;

            uint version = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8, 4));
            if (version != HmbVersion) return;

            int dim = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12, 4));
            int total = (int)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(16, 8));
            int vectorTableOffset = (int)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(24, 8));
            int recordTableOffset = (int)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(32, 8));
            int stringTableOffset = (int)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(40, 8));
            int stringTableSize = (int)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(48, 8));
            _createdAtUs = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(56, 8));

            if (dim <= 0 || dim > 4096) dim = DefaultEmbeddingDim;
            EmbeddingDim = dim;

            _records.Clear();
            var strSpan = data.AsSpan(stringTableOffset, stringTableSize);

            for (int i = 0; i < total; i++)
            {
                int rOff = recordTableOffset + i * RecordSize;
                if (rOff + RecordSize > data.Length) break;

                ulong id = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(rOff + 0, 8));
                float weight = BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(rOff + 16, 4));
                float salience = BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(rOff + 20, 4));
                long timestamp = BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(rOff + 24, 8));
                ulong accessCount = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(rOff + 32, 8));

                int conceptOff = (int)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(rOff + 40, 8));
                int conceptLen = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(rOff + 48, 4));
                int contentOff = (int)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(rOff + 52, 8));
                int contentLen = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(rOff + 60, 4));
                int catOff = (int)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(rOff + 64, 8));
                int catLen = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(rOff + 72, 4));
                int vecIdx = (int)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(rOff + 76, 8));

                string concept = Encoding.UTF8.GetString(strSpan.Slice(conceptOff, conceptLen));
                string content = Encoding.UTF8.GetString(strSpan.Slice(contentOff, contentLen));
                string category = Encoding.UTF8.GetString(strSpan.Slice(catOff, catLen));

                var emb = new float[dim];
                int vOff = vectorTableOffset + vecIdx * dim * 4;
                if (vOff + dim * 4 <= data.Length)
                {
                    for (int d = 0; d < dim; d++)
                        emb[d] = BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(vOff + d * 4, 4));
                }

                if (id >= _nextId) _nextId = id + 1UL;

                _records.Add(new HmbRecord
                {
                    Id = id,
                    ConceptName = concept,
                    TextContent = content,
                    Category = category,
                    Weight = weight,
                    EmotionalSalience = salience,
                    TimestampUs = timestamp,
                    AccessCount = accessCount,
                    Embedding = emb
                });
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[sanctuary-hmb] Failed to load .hmb vault ({VaultPath}): {ex.Message}");
        }
        finally { _rw.ExitWriteLock(); }
    }

    private void SaveToDiskUnsafe()
    {
        int total = _records.Count;
        int dim = EmbeddingDim;
        ulong now = NowMicroseconds();
        if (_createdAtUs == 0) _createdAtUs = now;

        using var strMs = new MemoryStream();
        var meta = new (ulong id, ulong domainHash, float weight, float salience, long ts, ulong access, ulong cOff, uint cLen, ulong tOff, uint tLen, ulong catOff, uint catLen, ulong vecIdx)[total];

        for (int i = 0; i < total; i++)
        {
            var r = _records[i];
            var conceptBytes = Encoding.UTF8.GetBytes(r.ConceptName ?? "");
            var contentBytes = Encoding.UTF8.GetBytes(r.TextContent ?? "");
            var catBytes = Encoding.UTF8.GetBytes(r.Category ?? "");

            ulong cOff = (ulong)strMs.Position;
            strMs.Write(conceptBytes);
            ulong tOff = (ulong)strMs.Position;
            strMs.Write(contentBytes);
            ulong catOff = (ulong)strMs.Position;
            strMs.Write(catBytes);

            meta[i] = (
                r.Id,
                Fnv1aHash64(r.Category ?? ""),
                r.Weight,
                r.EmotionalSalience,
                r.TimestampUs,
                r.AccessCount,
                cOff, (uint)conceptBytes.Length,
                tOff, (uint)contentBytes.Length,
                catOff, (uint)catBytes.Length,
                (ulong)i
            );
        }

        var strBytes = strMs.ToArray();
        long vectorTableSize = (long)total * dim * 4L;
        long recordTableSize = (long)total * RecordSize;
        long stringTableSize = strBytes.LongLength;

        ulong vectorTableOffset = HeaderSize;
        ulong recordTableOffset = vectorTableOffset + (ulong)vectorTableSize;
        ulong stringTableOffset = recordTableOffset + (ulong)recordTableSize;

        var totalBytes = HeaderSize + vectorTableSize + recordTableSize + stringTableSize;
        var buf = new byte[totalBytes];

        // 1. 136-byte HAVENMEM v2 header
        Encoding.ASCII.GetBytes(HmbMagic, buf.AsSpan(0, 8));
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(8, 4), HmbVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(12, 4), (uint)dim);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(16, 8), (ulong)total);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(24, 8), vectorTableOffset);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(32, 8), recordTableOffset);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(40, 8), stringTableOffset);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(48, 8), (ulong)stringTableSize);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(56, 8), _createdAtUs);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(64, 8), now);

        // 2. Float32 little-endian vector table
        int vBase = (int)vectorTableOffset;
        for (int i = 0; i < total; i++)
        {
            var emb = _records[i].Embedding;
            int rowOff = vBase + i * dim * 4;
            for (int d = 0; d < dim; d++)
            {
                float val = d < emb.Length ? emb[d] : 0f;
                BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(rowOff + d * 4, 4), val);
            }
        }

        // 3. 84-byte record table
        int rBase = (int)recordTableOffset;
        for (int i = 0; i < total; i++)
        {
            var m = meta[i];
            int off = rBase + i * RecordSize;
            BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(off + 0, 8), m.id);
            BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(off + 8, 8), m.domainHash);
            BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(off + 16, 4), m.weight);
            BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(off + 20, 4), m.salience);
            BinaryPrimitives.WriteInt64LittleEndian(buf.AsSpan(off + 24, 8), m.ts);
            BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(off + 32, 8), m.access);
            BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(off + 40, 8), m.cOff);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(off + 48, 4), m.cLen);
            BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(off + 52, 8), m.tOff);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(off + 60, 4), m.tLen);
            BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(off + 64, 8), m.catOff);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(off + 72, 4), m.catLen);
            BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(off + 76, 8), m.vecIdx);
        }

        // 4. UTF-8 string table
        Buffer.BlockCopy(strBytes, 0, buf, (int)stringTableOffset, strBytes.Length);

        // Atomic write via temp + overwrite move
        var dir = Path.GetDirectoryName(VaultPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmpPath = VaultPath + ".tmp";
        File.WriteAllBytes(tmpPath, buf);
        File.Move(tmpPath, VaultPath, overwrite: true);
    }
}
