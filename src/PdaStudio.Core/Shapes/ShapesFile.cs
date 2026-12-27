using PdaStudio.Text;
using System.Buffers.Binary;
using System.Text;

namespace PdaStudio.Core.Shapes;

/// <summary>Triangle mesh of one shape, in local coordinates.</summary>
public sealed class Mesh
{
    public required uint Id;
    public required string Name;
    public required float[] Positions;          // x,y,z per vertex
    public required int[] Indices;              // 3 per triangle
    public required (int FirstIndex, int Count)[] Subsets;
    public bool Skinned;
    /// <summary>For merged models: which part (entry of skinBindNodeIds) each vertex belongs to.</summary>
    public byte[]? Bones;
    public float[]? Uv;                         // u,v per vertex (first set)
}

/// <summary>
/// Reader for GIANTS .i3d.shapes files (versions 7 to 10).
/// Every read call of the original format advances the cipher by whole 64-byte blocks, so the
/// entity table can be scanned cheaply and only the shapes that are needed get decrypted.
/// </summary>
public sealed class ShapesFile
{
    private readonly record struct Entry(int Type, int Offset, int Size, ulong Block);

    private readonly byte[] _file;
    private readonly uint[] _key = new uint[16];
    private readonly Dictionary<uint, Entry> _shapes = new();

    public int Version { get; }
    public int EntityCount { get; }
    public int ShapeCount => _shapes.Count;
    public Dictionary<int, int> TypeCounts { get; } = new();

    public ShapesFile(byte[] file)
    {
        _file = file;
        if (file.Length < 8 || file[0] < 7 || file[0] > 10)
            throw new NotSupportedException(L.F($"Nicht unterstützte Shapes-Version {(file.Length > 0 ? file[0] : -1)} (unterstützt: 7 bis 10)."));
        Version = file[0];
        int seed = file[2];
        Array.Copy(KeyTable.Words, seed << 4, _key, 0, 16);
        _key[8] = 0;
        _key[9] = 0;

        int pos = 4;
        ulong block = 0;
        int count = ReadInt(ref pos, ref block);
        if (count < 0 || count > 1_000_000) throw new InvalidDataException(L.T("Shapes-Datei lässt sich nicht entschlüsseln."));
        EntityCount = count;

        Span<byte> head = stackalloc byte[256];
        for (int i = 0; i < count; i++)
        {
            int type = ReadInt(ref pos, ref block);
            int size = ReadInt(ref pos, ref block);
            if (size < 0 || pos + size > file.Length) throw new InvalidDataException(L.F($"Ungültige Eintragsgröße bei Eintrag {i}."));
            TypeCounts[type] = TypeCounts.GetValueOrDefault(type) + 1;

            if (type is 1 or 4 or 5 && size >= 8)   // meshes; 4/5 are tree variants
            {
                int n = Math.Min(size, head.Length);
                file.AsSpan(pos, n).CopyTo(head);
                Decrypt(head[..n], block);
                int nameLength = BinaryPrimitives.ReadInt32LittleEndian(head);
                int idAt = 4 + ((nameLength + 3) & ~3);
                if (nameLength >= 0 && idAt + 4 <= n)
                    _shapes[BinaryPrimitives.ReadUInt32LittleEndian(head[idAt..])] = new Entry(type, pos, size, block);
            }
            pos += size;
            block += (ulong)((size + 63) / 64);
        }
    }

    private int ReadInt(ref int pos, ref ulong block)
    {
        Span<byte> b = stackalloc byte[4];
        _file.AsSpan(pos, 4).CopyTo(b);
        Decrypt(b, block);
        pos += 4;
        block += 1;
        return BinaryPrimitives.ReadInt32LittleEndian(b);
    }

    private void Decrypt(Span<byte> data, ulong block)
    {
        Span<uint> key = stackalloc uint[16];
        Span<uint> t = stackalloc uint[16];
        _key.CopyTo(key);
        for (int off = 0; off < data.Length; off += 64, block++)
        {
            key[8] = (uint)block;
            key[9] = (uint)(block >> 32);
            key.CopyTo(t);
            for (int round = 0; round < 10; round++)
            {
                S1(t, 0x0, 0xC, 0x4, 0x8); S1(t, 0x5, 0x1, 0x9, 0xD); S1(t, 0xA, 0x6, 0xE, 0x2); S1(t, 0xF, 0xB, 0x3, 0x7);
                S2(t, 0x3, 0x0, 0x1, 0x2); S2(t, 0x4, 0x5, 0x6, 0x7); S1(t, 0xA, 0x9, 0xB, 0x8); S2(t, 0xE, 0xF, 0xC, 0xD);
            }
            int n = Math.Min(64, data.Length - off);
            for (int i = 0; i < n; i++)
                data[off + i] ^= (byte)((key[i >> 2] + t[i >> 2]) >> ((i & 3) * 8));
        }
    }

    private static void S1(Span<uint> k, int a, int b, int c, int d)
    {
        k[c] ^= uint.RotateLeft(k[b] + k[a], 7);
        k[d] ^= uint.RotateLeft(k[c] + k[a], 9);
        k[b] ^= uint.RotateLeft(k[c] + k[d], 13);
        k[a] ^= uint.RotateRight(k[b] + k[d], 14);
    }

    private static void S2(Span<uint> k, int a, int b, int c, int d)
    {
        k[c] ^= uint.RotateLeft(k[b] + k[a], 7);
        k[d] ^= uint.RotateLeft(k[b] + k[c], 9);
        k[a] ^= uint.RotateLeft(k[c] + k[d], 13);
        k[b] ^= uint.RotateRight(k[d] + k[a], 14);
    }

    public bool Contains(uint shapeId) => _shapes.ContainsKey(shapeId);

    /// <summary>Decrypts and decodes one mesh (up to the vertex positions). Thread safe.</summary>
    public Mesh ReadMesh(uint shapeId)
    {
        var e = _shapes[shapeId];
        var d = _file.AsSpan(e.Offset, e.Size).ToArray();
        Decrypt(d, e.Block);
        var r = new Cursor(d);

        int nameLength = r.Int();
        string name = Encoding.ASCII.GetString(r.Bytes(nameLength));
        r.Align(4);
        uint id = r.UInt();
        if (e.Type != 5) r.Skip(16);                       // bounding sphere
        uint corners = r.UInt();
        int subsetCount = checked((int)r.UInt());
        int vertexCount = checked((int)r.UInt());
        uint options = r.UInt();
        if (Version >= 9) r.Skip(4);

        var subsets = new (int, int)[subsetCount];
        int uvSets = System.Numerics.BitOperations.PopCount(options & 0x1E);
        for (int i = 0; i < subsetCount; i++)
        {
            r.Skip(8);                                     // first vertex, vertex count
            int first = (int)r.UInt();
            int num = (int)r.UInt();
            subsets[i] = (first, num);
            if (Version >= 6) r.Skip(4 * uvSets);          // UV densities
        }
        if (Version >= 10)
        {
            for (int i = 0; i < subsetCount; i++)          // material slot names, 2-byte aligned
            {
                r.Skip(r.UShort());
                r.Align(2);
            }
            r.Align(4);
        }
        if (Version == 9) r.Skip(4);

        var indices = new int[corners];
        bool wide = vertexCount > ushort.MaxValue + 1;
        for (int i = 0; i < indices.Length; i++) indices[i] = wide ? (int)r.UInt() : r.UShort();
        r.Align(4);
        var positions = new float[vertexCount * 3];
        for (int i = 0; i < positions.Length; i++) positions[i] = r.Float();

        foreach (int index in indices)
            if ((uint)index >= (uint)vertexCount) throw new InvalidDataException(L.F($"Shape {name}: Index außerhalb des Bereichs."));

        // then, if flagged: normals (3 floats), tangents (4 floats), up to four UV sets (2 floats each),
        // vertex colours (4 floats) and, for merged models, one part number per vertex
        float[]? uv = null;
        byte[]? bones = null;
        bool skinned = (options & 0x40) != 0;
        if ((options & 0x02) != 0 || skinned)
        {
            if ((options & 0x01) != 0 && r.Left >= 12L * vertexCount) r.Skip(12 * vertexCount);
            if ((options & 0x80) != 0 && r.Left >= 16L * vertexCount) r.Skip(16 * vertexCount);
            if ((options & 0x02) != 0 && r.Left >= 8L * vertexCount)
            {
                uv = new float[vertexCount * 2];
                for (int i = 0; i < uv.Length; i++) uv[i] = r.Float();
            }
            // only the form with a single part per vertex (0x100), which is what merged models use
            if (skinned && (options & 0x100) != 0)
            {
                long before = 8L * vertexCount * System.Numerics.BitOperations.PopCount(options & 0x1C) + ((options & 0x20) != 0 ? 16L * vertexCount : 0);
                if (r.Left >= before + vertexCount)
                {
                    r.Skip((int)before);
                    bones = r.Bytes(vertexCount).ToArray();
                }
            }
        }

        return new Mesh { Id = id, Name = name, Positions = positions, Indices = indices, Subsets = subsets, Skinned = skinned, Bones = bones, Uv = uv };
    }

    private ref struct Cursor(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> _d = data;
        private int _p;
        public int Left => _d.Length - _p;

        public ReadOnlySpan<byte> Bytes(int n) { var s = _d.Slice(_p, n); _p += n; return s; }
        public void Skip(int n) => _p += n;
        public void Align(int size) => _p = (_p + size - 1) / size * size;
        public int Int() => BinaryPrimitives.ReadInt32LittleEndian(Bytes(4));
        public uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        public ushort UShort() => BinaryPrimitives.ReadUInt16LittleEndian(Bytes(2));
        public float Float() => BinaryPrimitives.ReadSingleLittleEndian(Bytes(4));
    }
}
