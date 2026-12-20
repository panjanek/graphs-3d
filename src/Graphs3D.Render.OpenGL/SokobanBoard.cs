using Graphs3D.Core.Sokoban;
using OpenTK.Mathematics;
using SkiaSharp;

namespace Graphs3D.Render.OpenGL;

/// <summary>Paint at output resolution so supersampling and scene fog leave the board crisp.</summary>
public sealed class SokobanBoard(SokobanGame game, Replay replay, ReplaySample? sample = null,
    string corner = "bottom-left", float widthFraction = .244f, float marginFraction = .043f) : IBoardOverlay
{
    private readonly int columns = game.Rows.Max(row => row.Length);
    private readonly int rows = game.Rows.Count;

    private float Tile(int width, int height) =>
        Math.Min(width * widthFraction / (columns + .9f), height * .32f / (rows + .9f));

    public Vector2 Footprint(int width, int height) =>
        new Vector2(columns + .9f, rows + .9f) * Tile(width, height) + new Vector2(height * marginFraction);

    public void Draw(SKCanvas canvas, int width, int height, int push)
    {
        float tile = Tile(width, height);
        float margin = height * marginFraction;
        var size = Footprint(width, height);
        float left = corner.EndsWith("right", StringComparison.Ordinal) ? width - size.X : margin;
        float top = corner.StartsWith("top", StringComparison.Ordinal) ? margin : height - size.Y;
        canvas.Save();
        canvas.Translate(left + .45f * tile, top + .45f * tile);
        canvas.Scale(tile);
        using var paint = new SKPaint { IsAntialias = true, StrokeCap = SKStrokeCap.Round };
        void Rect(float x, float y, float w, float h, float radius, uint color)
        {
            paint.Color = new(color);
            paint.Style = SKPaintStyle.Fill;
            canvas.DrawRoundRect(x, y, w, h, radius, radius, paint);
        }
        void Line(float x, float y, float xx, float yy, float thickness, uint color)
        {
            paint.Style = SKPaintStyle.Stroke;
            paint.Color = new(color);
            paint.StrokeWidth = thickness;
            canvas.DrawLine(x, y, xx, yy, paint);
        }
        void Disc(float x, float y, float radius, uint color)
        {
            paint.Style = SKPaintStyle.Fill;
            paint.Color = new(color);
            canvas.DrawCircle(x, y, radius, paint);
        }
        Rect(-.45f, -.36f, columns + .9f, rows + .9f, .52f, 0x6201070f);
        Rect(-.45f, -.45f, columns + .9f, rows + .9f, .52f, 0xff41576c);
        float stroke = 1.25f / tile;
        Rect(-.45f + stroke, -.45f + stroke, columns + .9f - 2 * stroke, rows + .9f - 2 * stroke, .50f, 0xff091321);

        foreach (var (x, y) in game.Cells)
            Rect(x + .012f, y + .012f, .976f, .976f, .05f, (x + y) % 2 == 0 ? 0xff1a2e42 : 0xff1e3348);
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < game.Rows[y].Length; x++)
            {
                if (game.Rows[y][x] != '#') continue;
                Rect(x + .02f, y + .02f, .96f, .99f, .09f, 0xff293a50);
                Rect(x + .02f, y - .024f, .96f, .872f, .095f, 0xff607990);
                Rect(x + .08f, y + .05f, .84f, .72f, .06f, 0xff556e85);
                Line(x + .13f, y + .02f, x + .86f, y + .02f, .026f, 0xff91a9bc);
            }

        foreach (int i in game.Goals.Indices())
        {
            var (col, row) = game.Cells[i];
            float x = col + .5f, y = row + .5f;
            Disc(x, y, .36f, 0xff113e4a);
            Disc(x, y, .295f, 0xff56e6d4);
            Disc(x, y, .228f, 0xff123745);
            Disc(x, y, .083f, 0xff56e6d4);
        }

        var player = game.Cells[sample?.From ?? replay.PlayerAt(game, push)];
        var next = sample.HasValue ? game.Cells[sample.Value.To] : player;
        float dx = (next.X - player.X) * (sample?.Fraction ?? 0);
        float dy = (next.Y - player.Y) * (sample?.Fraction ?? 0);
        foreach (int i in replay.Positions[push].Boxes.Indices())
        {
            bool moving = sample is { Pushing: true, Fraction: > 0 } action && action.To == i;
            bool placed = !moving && game.Goals.Contains(i);
            float x = game.Cells[i].X + (moving ? dx : 0), y = game.Cells[i].Y + (moving ? dy : 0);
            uint trim = placed ? 0xff65e3cf : 0xffffc16a;
            Rect(x + .05f, y + .08f, .9f, .93f, .10f, 0xba040e15);
            Rect(x + .074f, y + .063f, .852f, .88f, .075f, placed ? 0xff18716a : 0xff98531d);
            Rect(x + .074f, y + .037f, .852f, .803f, .075f, trim);
            Rect(x + .167f, y + .135f, .666f, .602f, .034f, placed ? 0xff116862 : 0xffaf611f);
            if (placed)
            {
                Line(x + .27f, y + .44f, x + .445f, y + .6f, .104f, 0xffe6fff6);
                Line(x + .445f, y + .6f, x + .744f, y + .29f, .104f, 0xffe6fff6);
            }
            else
            {
                for (int j = 0; j < 3; j++)
                    Rect(x + .19f + j * .212f, y + .16f, .19f, .56f, .01f, 0xffdb8635);
                Line(x + .195f, y + .19f, x + .805f, y + .73f, .11f, 0x8099531e);
                Line(x + .195f, y + .16f, x + .805f, y + .695f, .092f, trim);
                Line(x + .195f, y + .695f, x + .805f, y + .16f, .092f, trim);
            }
            Line(x + .165f, y + .075f, x + .83f, y + .075f, .038f, 0xaffeefd2);
        }

        float px = player.X + dx + .5f, py = player.Y + dy + .47f;
        Disc(px, py + .07f, .42f, 0xb5000911);
        Disc(px, py, .393f, 0xff53ecde);
        Disc(px, py, .345f, 0xff233e50);
        using var light = SKShader.CreateRadialGradient(new(px - .105f, py - .125f), .45f,
            [new(0xffffffff), new(0xffebfbff), new(0xff6a94b1)], [0, .45f, 1], SKShaderTileMode.Clamp);
        paint.Shader = light;
        Disc(px, py, .304f, 0xffffffff);
        canvas.Restore();
    }
}
