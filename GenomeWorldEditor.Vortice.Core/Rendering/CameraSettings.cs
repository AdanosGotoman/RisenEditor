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
    public float UpY { get; set; } = 1;
    [Category("Camera (Up)"), DisplayName("z")]
    public float UpZ { get; set; }

    internal Matrix4x4 GridViewProjection(float aspect)
        => ViewProjection(new Vector3(EyeX, EyeY, EyeZ), new Vector3(AtX, AtY, AtZ), aspect);

    internal Matrix4x4 CubeViewProjection(float aspect)
        => ViewProjection(new Vector3(0, 0, 25f), Vector3.Zero, aspect);

    private Matrix4x4 ViewProjection(Vector3 eye, Vector3 target, float aspect)
    {
        var view = Matrix4x4.CreateLookAt(eye, target, new Vector3(UpX, UpY, UpZ));
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, aspect, 0.1f, 100);
        return view * projection;
    }
}
