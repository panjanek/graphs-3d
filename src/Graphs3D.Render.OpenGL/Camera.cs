using OpenTK.Mathematics;

namespace Graphs3D.Render.OpenGL;

public sealed record StillOptions(int Width = 1920, int Height = 1080, int Samples = 2,
    float Yaw = 0, float Pitch = 0, float? FollowDistance = null, int Push = 0,
    bool ShowRoute = true, bool ShowBoard = true, FrameView? View = null,
    float EdgeFraction = 0, bool ShowMarker = true, bool Trail = true, float Time = 0, int Index = 0);

public readonly record struct FrameView(Vector3 Eye, Vector3 Target, float Yaw, float Fov, Vector3? Right = null);

internal readonly record struct Camera(Vector3 Eye, Vector3 Right, Vector3 Up, Vector3 Forward,
    float Focal, float Distance)
{
    internal static Camera Frame(Scene scene, StillOptions options, Vector2 inset = default)
    {
        if (options.View is { } view)
        {
            var delta = view.Target - view.Eye;
            var direction = delta.Normalized();
            float heading = MathHelper.DegreesToRadians(view.Yaw);
            // Project the unwrapped yaw's right axis onto the view plane. This
            // stays continuous even at vertical pitch and while the eye lags.
            var horizontal = view.Right ?? new Vector3(MathF.Cos(heading), 0, -MathF.Sin(heading));
            var vertical = Vector3.Cross(horizontal, direction).Normalized();
            return new(view.Eye, Vector3.Cross(direction, vertical), vertical, direction,
                .5f * options.Height / MathF.Tan(MathHelper.DegreesToRadians(view.Fov * .5f)), delta.Length);
        }
        float yaw = MathHelper.DegreesToRadians(options.Yaw);
        float pitch = MathHelper.DegreesToRadians(options.Pitch);
        var right = new Vector3(MathF.Cos(yaw), 0, -MathF.Sin(yaw));
        var forward = new Vector3(-MathF.Sin(yaw) * MathF.Cos(pitch), -MathF.Sin(pitch), -MathF.Cos(yaw) * MathF.Cos(pitch));
        var up = Vector3.Cross(right, forward);
        float focal = 0.5f * options.Height / MathF.Tan(MathHelper.DegreesToRadians(21));
        if (options.FollowDistance is float distance)
        {
            var target = scene.Points[scene.Route[options.Push]].Xyz;
            return new(target - forward * distance, right, up, forward, focal, distance);
        }

        // Fit a perspective frustum in the requested basis. Solve for the minimum
        // eye distance, then center the projected extrema in the available frame.
        float xSlope = options.Width * 0.435f / focal, ySlope = options.Height * 0.426f / focal;
        float left = float.PositiveInfinity, bottom = left, closest = left;
        float top = float.NegativeInfinity, rightmost = top;
        foreach (var point in scene.Points)
        {
            float x = Vector3.Dot(point.Xyz, right), y = Vector3.Dot(point.Xyz, up), z = Vector3.Dot(point.Xyz, forward);
            left = Math.Min(left, x + z * xSlope);
            rightmost = Math.Max(rightmost, x - z * xSlope);
            bottom = Math.Min(bottom, y + z * ySlope);
            top = Math.Max(top, y - z * ySlope);
            closest = Math.Min(closest, z);
        }
        float back = Math.Max(2 - closest, Math.Max((top - bottom) / (2 * ySlope), (rightmost - left) / (2 * xSlope)));
        var center = new Vector2((left + rightmost) / 2, (bottom + top) / 2);
        if (inset != Vector2.Zero)
        {
            // Shift right/up only as far as necessary to clear the lower-left board.
            // Each point must clear at least one of its two inner edges.
            var limit = (inset + new Vector2(.034f * options.Height)
                - new Vector2(options.Width, options.Height) * .5f) / focal;
            foreach (var point in scene.Points)
            {
                float x = Vector3.Dot(point.Xyz, right), y = Vector3.Dot(point.Xyz, up), z = Vector3.Dot(point.Xyz, forward);
                float dx = (rightmost - x + z * limit.X) / (xSlope - limit.X);
                float dy = (top - y + z * limit.Y) / (ySlope - limit.Y);
                back = Math.Max(back, Math.Min(dx, dy));
            }
            foreach (var point in scene.Points)
            {
                float depth = back + Vector3.Dot(point.Xyz, forward);
                float x = Vector3.Dot(point.Xyz, right) - depth * limit.X;
                float y = Vector3.Dot(point.Xyz, up) - depth * limit.Y;
                if (center.X <= x || center.Y <= y) continue;
                if (x >= rightmost - back * xSlope && (y < top - back * ySlope || center.X - x <= center.Y - y))
                    center.X = x;
                else center.Y = Math.Max(top - back * ySlope, y);
            }
        }
        var eye = right * center.X + up * center.Y - forward * back;
        float centerDistance = scene.Points.Average(p => Vector3.Dot(p.Xyz - eye, forward));
        return new(eye, right, up, forward, focal, centerDistance);
    }

    public void Apply(GpuProgram program, StillOptions options, Scene scene)
    {
        program.Use();
        program.Set("eye", Eye);
        program.Set("rightAxis", Right);
        program.Set("upAxis", Up);
        program.Set("forwardAxis", Forward);
        program.Set("size", new Vector2(options.Width, options.Height));
        program.Set("focal", Focal);
        program.Set("distanceScale", Distance);
        program.Set("samples", (float)options.Samples);
        program.Set("frameTime", options.Time);
        program.Set("cursor", options.Trail ? options.Push + 1f + options.EdgeFraction : scene.Route.Length);
        program.Set("markerVisible", options.ShowMarker ? 1 : 0);
        program.Set("markerPosition", scene.Marker(options.Push, options.EdgeFraction));
        program.Set("pathLength", options.ShowRoute ? scene.Route.Length : 0);
        program.Set("density", Math.Clamp(MathF.Log10(scene.Points.Length / 150f) / 2, 0, 1));
        float crowding = options.FollowDistance.HasValue
            ? Math.Clamp(MathF.Log10(scene.Points.Length / 10000f), 0, 1)
            : Math.Clamp(MathF.Log10(scene.Points.Length / 6500f), 0, 1.5f);
        program.Set("crowding", crowding);
        program.Set("closeView", options.FollowDistance.HasValue ? 1 : 0);
    }
}
