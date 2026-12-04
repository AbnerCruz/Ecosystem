using Lunet.Graphics;
using Lunet.Studio;

namespace Lunet.Tests;

public sealed class TiledJsonTests
{
    private const string Source = """
        {
          "orientation":"orthogonal", "infinite":false, "width":2, "height":1, "tilewidth":8, "tileheight":8,
          "properties":[{"name":"title","type":"string","value":"Praça"}],
          "tilesets":[{"firstgid":12,"name":"Accent","image":"atlas.png","tilewidth":8,"tileheight":8,
                       "tilecount":2,"columns":2,"imagewidth":16,"imageheight":8,
                       "tiles":[{"id":0,"properties":[{"name":"damage","type":"int","value":4}]}]}],
          "layers":[{"name":"walk","type":"tilelayer","width":2,"height":1,"opacity":0.25,"locked":true,"data":[12,0],
                     "properties":[{"name":"collision","type":"bool","value":true},
                                   {"name":"factor","type":"float","value":0.75}]}]
        }
        """;

    [Fact]
    public void ImportExportKeepsTypedPropertiesOpacityCollisionAndTileIdentity()
    {
        var a = TiledJson.Import(Source, "Textures/atlas.png", 16, 8);
        Assert.Equal(1, a.GetTile(0, new(0, 0)));
        Assert.Equal(0, a.GetTile(0, new(1, 0)));
        Assert.True(a.IsCollisionLayer(0));
        Assert.True(a.IsLayerLocked(0));
        Assert.Equal(0.25f, a.GetLayerOpacity(0));
        var session = new TileStudioSession(a, 2);
        session.BeginStroke();
        Assert.False(session.Paint(1, 0));
        Assert.False(session.EndStroke());
        session.ToggleLocked();
        session.BeginStroke();
        Assert.True(session.Paint(1, 0));
        Assert.True(session.EndStroke());

        var b = TileMap.Parse(session.Map.ToJson());
        var c = TiledJson.Import(TiledJson.Export(b, "atlas.png", 16, 8), b.TexturePath, 16, 8);
        Assert.Equal(1, c.GetTile(0, new(1, 0)));
        Assert.Equal(0.25f, c.GetLayerOpacity(0));
        Assert.Equal("Praça", c.Metadata.GetProperty("tiledProperties")[0].GetProperty("value").GetString());
        Assert.Equal(4, c.Metadata.GetProperty("tiles")[0].GetProperty("properties")[0].GetProperty("value").GetInt32());
        Assert.Contains(c.LayerMetadata(0).GetProperty("tiledProperties").EnumerateArray(),
            item => item.GetProperty("name").GetString() == "factor" && item.GetProperty("value").GetDouble() == 0.75);
    }

    [Theory]
    [InlineData("[2147483660,0]")]
    [InlineData("[14,0]")]
    public void UnsupportedGidsAreRejected(string gids)
    {
        Assert.Throws<InvalidDataException>(() => TiledJson.Import(Source.Replace("[12,0]", gids, StringComparison.Ordinal),
            "Textures/atlas.png", 16, 8));
    }
}
