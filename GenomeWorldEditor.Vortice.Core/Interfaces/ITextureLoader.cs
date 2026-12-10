using Vortice.Direct3D11;

namespace GenomeWorldEditor.Dx11.Interfaces;

/// <summary>
/// Loads textures from files and creates Direct3D texture resources.
/// </summary>
public interface ITextureLoader
{
    /// <summary>
    /// Loads a texture from file with optional resizing.
    /// </summary>
    /// <param name="fileName">Name or path of the image file.</param>
    /// <param name="width">Requested texture width in pixels, or zero to keep the original width.</param>
    /// <param name="height">Requested texture height in pixels, or zero to keep the original height.</param>
    /// <returns>A texture with the resolved width and height. The caller owns it.</returns>
    ID3D11Texture2D LoadTexture(string fileName, int width = 0, int height = 0);
}
