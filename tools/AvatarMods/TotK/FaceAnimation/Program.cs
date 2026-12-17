using System.Text.Json;
using BfresLibrary;

if (args.Length != 3)
    throw new ArgumentException("Pass the stock BFRES, output BFRES and face track bindings.");

var textures = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(args[2]))
    ?? throw new InvalidDataException("Missing face track bindings.");
var stock = new ResFile(args[0]);
var routes = stock.ShaderParamAnims.Keys
    .Where(name => name.StartsWith("Face_", StringComparison.Ordinal) && name.EndsWith("_fts", StringComparison.Ordinal))
    .ToDictionary(name => name, name => textures.GetValueOrDefault(Expression(name), textures["neutral"]));
if (!routes.ContainsKey("Face_Hot_fts") || !routes.ContainsKey("Face_Cold_fts") || !routes.ContainsKey("Face_Default_fts"))
    throw new InvalidDataException("This TotK animation archive is missing its weather or neutral face tracks.");
var expected = new Dictionary<string, int>();
foreach (var (name, texture) in routes)
{
    if (!stock.ShaderParamAnims.TryGetValue(name, out var animation) || animation.TextureNames.Count != 0 ||
        animation.MaterialAnimDataList.Any(material => material.Name == "Mt_Face"))
        throw new InvalidDataException($"Cannot bind the texture for {name}.");

    expected.Add(name, animation.FrameCount);
    var curve = new AnimCurve
    {
        CurveType = AnimCurveType.StepInt, FrameType = AnimCurveFrameType.Byte, KeyType = AnimCurveKeyType.SByte,
        Frames = [0, 1], EndFrame = 1, Keys = new float[2, 1]
    };
    var face = new MaterialAnimData
    {
        Name = "Mt_Face", ShaderParamCurveIndex = ushort.MaxValue, TexturePatternCurveIndex = 0,
        BeginVisalConstantIndex = ushort.MaxValue, VisalCurveIndex = ushort.MaxValue,
        VisualConstantIndex = ushort.MaxValue,
        PatternAnimInfos = [new PatternAnimInfo { Name = "_a0", BeginConstant = ushort.MaxValue, CurveIndex = 0, SubBindIndex = -1 }],
        Curves = [curve], BaseDataList = [0]
    };
    // The avatar paints eyes and mouth onto Mt_Face and disables the stock eyeball meshes.
    // Use a texture-only track to let the game bind this as a texture animation.
    animation.MaterialAnimDataList = [face];
    animation.BindIndices = [ushort.MaxValue];
    animation.TextureNames.Add(texture, new TextureRef { Name = texture });
    animation.TextureBindArray = [-1];
}

stock.Save(args[1]);
var verified = new ResFile(args[1]);
if (!stock.SkeletalAnims.Keys.ToHashSet().SetEquals(verified.SkeletalAnims.Keys) ||
    !stock.ExternalFiles.Keys.ToHashSet().SetEquals(verified.ExternalFiles.Keys))
    throw new InvalidDataException("The animation archive lost stock entries.");
foreach (var (name, texture) in routes)
{
    if (!verified.ShaderParamAnims.TryGetValue(name, out var animation) &&
        !verified.TexPatternAnims.TryGetValue(name, out animation))
        throw new InvalidDataException($"The face track {name} is missing.");
    var face = animation.MaterialAnimDataList.Single();
    if (animation.FrameCount != expected[name] || !animation.TextureNames.Keys.SequenceEqual(new[] { texture }) ||
        face.Name != "Mt_Face" || face.PatternAnimInfos.Single().Name != "_a0" ||
        face.Curves.Single().Keys.Cast<float>().Any(key => key != 0))
        throw new InvalidDataException($"The face track {name} failed round-trip verification.");
}
Console.WriteLine($"Verified {routes.Count} automatic face texture tracks with stock skeletal animations.");

static string Expression(string name) => name switch
{
    _ when name.StartsWith("Face_Cold", StringComparison.Ordinal) => "shivering",
    _ when name.StartsWith("Face_Hot", StringComparison.Ordinal) => "overheated",
    _ when name.StartsWith("Face_Smile", StringComparison.Ordinal) || name == "Face_Get_fts" => "happy",
    _ when name.StartsWith("Face_Battle", StringComparison.Ordinal) ||
           name.StartsWith("Face_Serious", StringComparison.Ordinal) => "focused",
    _ when name.StartsWith("Face_Damage", StringComparison.Ordinal) || name == "Face_Panic_fts" => "surprised",
    _ => "neutral"
};
