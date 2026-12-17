using BfresLibrary;
using BfresLibrary.Helpers;
using McSharp;
using System.Text.Json;

if (args[0] == "pack")
{
    var original = File.ReadAllBytes(args[1]);
    var edited = File.ReadAllBytes(args[2]);
    var offset = McEncoder.FindFmshOffset(original);
    if (!MeshCodec.TryGetMeshLayout(edited, original.AsSpan(offset), out var layout))
        throw new InvalidDataException("Missing mesh layout.");
    var index = edited.AsSpan((int)layout.IndexOffset, (int)layout.IndexSize);
    var vertex = edited.AsSpan((int)layout.VertexOffset, (int)layout.VertexSize);
    var section = FmshEncoder.EncodeZstd(index, vertex, layout.IndexAlign, layout.VertexAlign);
    var body = edited.AsSpan(0, (int)BitConverter.ToUInt32(edited, 0x1c));
    var output = McEncoder.CompressMcWithFmsh(body, section, McEncoder.GetTotalDecompressedSize(body, section));
    var test = MeshCodec.DecompressMc(output) ?? throw new InvalidDataException("Could not decode replacement.");
    if (!test.AsSpan((int)layout.IndexOffset,index.Length).SequenceEqual(index) ||
        !test.AsSpan((int)layout.VertexOffset,vertex.Length).SequenceEqual(vertex))
        throw new InvalidDataException("Repacked streams differ from the replacement.");
    File.WriteAllBytes(args[3], output);
    return;
}

foreach (var file in args)
{
    var package = File.ReadAllBytes(file);
    var decoded = MeshCodec.DecompressMc(package) ?? throw new InvalidDataException(file);
    var fmsh = McEncoder.FindFmshOffset(package);
    if (!MeshCodec.TryGetMeshLayout(decoded, package.AsSpan(fmsh), out var layout))
        throw new InvalidDataException("Missing mesh layout.");
    File.WriteAllBytes(file + ".decoded", decoded);
    var resource = new ResFile(new MemoryStream(decoded));
    var model = resource.Models.Values.Single();
    var bones = model.Skeleton.Bones.Values.Select(b => new { b.Name, b.ParentIndex,
        Position = new[] {b.Position.X,b.Position.Y,b.Position.Z},
        Rotation = new[] {b.Rotation.X,b.Rotation.Y,b.Rotation.Z,b.Rotation.W},
        Scale = new[] {b.Scale.X,b.Scale.Y,b.Scale.Z} }).ToArray();
    var shapes = model.Shapes.Values.Select(shape => {
        var buffer = model.VertexBuffers[shape.VertexBufferIndex];
        var p = new VertexBufferHelper(buffer)["_p0"].Data;
        return new { shape.Name, shape.VertexSkinCount, shape.BoneIndex,
            Min = new[]{p.Min(v=>v.X),p.Min(v=>v.Y),p.Min(v=>v.Z)}, Max = new[]{p.Max(v=>v.X),p.Max(v=>v.Y),p.Max(v=>v.Z)},
            Textures = model.Materials[shape.MaterialIndex].TextureRefs.Select(t=>t.Name),
            buffer.VertexCount,
            Buffers = buffer.Buffers.Select(b=>new {b.Stride, Offset=Find(decoded, b.Data[0], layout.VertexOffset, layout.VertexSize)}),
            Attributes = buffer.Attributes.Values.Select(a=>new {a.Name, a.BufferIndex,a.Offset,Format=a.Format.ToString()}),
            Meshes = shape.Meshes.Select(m=>new {m.IndexCount,m.FirstVertex,Format=m.IndexFormat.ToString(),
                Offset=Find(decoded,m.IndexBuffer.Data[0],layout.IndexOffset,layout.IndexSize)})
        };
    });
    File.WriteAllText(file+".json",JsonSerializer.Serialize(new { bones, shapes, model.Skeleton.NumSmoothMatrices, model.Skeleton.MatrixToBoneList }));
}
static int Find(byte[] decoded, byte[] needle, uint start, uint size)
{
    var span = decoded.AsSpan((int)start,(int)size);
    var i = span.IndexOf(needle);
    if (i < 0) throw new InvalidDataException("Missing buffer.");
    return (int)start + i;
}
