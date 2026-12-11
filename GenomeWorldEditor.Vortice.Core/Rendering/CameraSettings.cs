using System.ComponentModel;
using System.Numerics;

namespace GenomeWorldEditor.Dx11.Rendering;

public sealed class CameraSettings
{
    [Category("Camera (Eye)"), DisplayName("x")]
    public float EyeX { get; set; }
    [Category("Camera (Eye)"), DisplayName("y")]
    public float EyeY { get; set; }
    [Category("Camera (Eye)"), DisplayName("z")]
    public float EyeZ { get; set; } = 2;

    [Category("Camera (At)"), DisplayName("x")]
    public float AtX { get; set; }
    [Category("Camera (At)"), DisplayName("y")]
    public float AtY { get; set; }
    [Category("Camera (At)"), DisplayName("z")]
    public float AtZ { get; set; }

    [Category("Camera (Up)"), DisplayName("x")]
    public float UpX { get; set; }
    [Category("Camera (Up)"), DisplayName("y")]
    public float UpY { get; set; } = 0;
    [Category("Camera (Up)"), DisplayName("z")]
    public float UpZ { get; set; } = 1;

    // Orbit controls used by viewport
    public float Yaw { get; set; } = 0.6f;
    public float Pitch { get; set; } = 0.4f;
    public float Distance { get; set; } = 25f;
    public Vector3 Target { get; set; } = Vector3.Zero;

    public void Orbit(float dx, float dy)
    {
        Yaw += dx;
        Pitch += dy;
        float limit = 1.45f;
        if (Pitch > limit) Pitch = limit;
        if (Pitch < -limit) Pitch = -limit;
    }

    public void Pan(float dx, float dy)
    {
        Vector3 eye = GetEye();
        Vector3 forward = Vector3.Normalize(Target - eye);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, new Vector3(UpX, UpY, UpZ)));
        Vector3 up = Vector3.Normalize(Vector3.Cross(right, forward));
        float s = Distance * 0.002f;
        Target += (-dx * s) * right + (dy * s) * up;
    }

    public void Zoom(float delta)
    {
        Distance *= delta > 0 ? 0.9f : 1.1f;
        if (Distance < 0.1f) Distance = 0.1f;
        if (Distance > 100000f) Distance = 100000f;
    }

    public Vector3 GetEye()
    {
        float cp = MathF.Cos(Pitch);
        // Z-up orbit (Blender-like): yaw around Z, pitch up/down
        return Target + new Vector3(cp * MathF.Cos(Yaw), cp * MathF.Sin(Yaw), MathF.Sin(Pitch)) * Distance;
    }

    internal Matrix4x4 GridViewProjection(float aspect)
        => ViewProjection(new Vector3(EyeX, EyeY, EyeZ), new Vector3(AtX, AtY, AtZ), aspect);

    internal Matrix4x4 CubeViewProjection(float aspect)
        => ViewProjection(GetEye(), Target, aspect);

    private Matrix4x4 ViewProjection(Vector3 eye, Vector3 target, float aspect)
    {
        var view = Matrix4x4.CreateLookAt(eye, target, new Vector3(UpX, UpY, UpZ));
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, aspect, 0.1f, 100000f);
        return view * projection;
    }
}
