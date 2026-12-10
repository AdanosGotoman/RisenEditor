using Vortice.Direct3D11;
using Vortice.DXGI;

namespace GenomeWorldEditor.Dx11.TextureLoading;

public static class DdsTextureLoader
{
    public static ID3D11Texture2D LoadTexture(ID3D11Device1 device, byte[] dds)
    {
        if (dds == null || dds.Length < 128) throw new InvalidDataException("DDS too small");
        if (ReadU32(dds, 0) != 0x20534444) throw new InvalidDataException("Not DDS");
        uint size = ReadU32(dds, 4);
        uint flags = ReadU32(dds, 8);
        uint height = ReadU32(dds, 12);
        uint width = ReadU32(dds, 16);
        uint pitchOrLinear = ReadU32(dds, 20);
        uint mipMapCount = ReadU32(dds, 28);
        uint pfSize = ReadU32(dds, 76);
        uint pfFlags = ReadU32(dds, 80);
        uint fourCC = ReadU32(dds, 84);
        uint rgbBitCount = ReadU32(dds, 88);
        uint rMask = ReadU32(dds, 92);
        uint gMask = ReadU32(dds, 96);
        uint bMask = ReadU32(dds, 100);
        uint aMask = ReadU32(dds, 104);

        Format format = Format.Unknown;
        bool isDx10 = fourCC == MakeFourCC("DX10");
        int headerSize = 128;
        if (isDx10)
        {
            if (dds.Length < 148) throw new InvalidDataException("DDS DX10 truncated");
            uint dxgiFormat = ReadU32(dds, 128);
            format = (Format)dxgiFormat;
            headerSize = 148;
        }
        else
        {
            format = FourCCToFormat(fourCC, pfFlags, rgbBitCount, rMask, gMask, bMask, aMask);
        }
        if (format == Format.Unknown) throw new InvalidDataException($"Unsupported DDS format fourCC=0x{fourCC:X8}");

        if (mipMapCount == 0) mipMapCount = 1;
        int offset = headerSize;
        var subresources = new SubresourceData[mipMapCount];
        uint w = width;
        uint h = height;
        for (int mip = 0; mip < mipMapCount; mip++)
        {
            int rowPitch;
            int slicePitch;
            GetSurfaceInfo(w, h, format, out rowPitch, out slicePitch);
            if (offset + slicePitch > dds.Length) { Array.Resize(ref subresources, mip); mipMapCount = (uint)mip; break; }
            var data = new byte[slicePitch];
            Buffer.BlockCopy(dds, offset, data, 0, slicePitch);
            // Need pinned data; CreateTexture2D overload takes Span/ReadOnlySpan for single level. For mips use SubresourceData[]
            subresources[mip] = new SubresourceData(System.Runtime.InteropServices.Marshal.AllocHGlobal(slicePitch), (uint)rowPitch, (uint)slicePitch);
            System.Runtime.InteropServices.Marshal.Copy(data, 0, subresources[mip].DataPointer, slicePitch);
            offset += slicePitch;
            w = Math.Max(1, w / 2);
            h = Math.Max(1, h / 2);
        }

        try
        {
            var desc = new Texture2DDescription(format, width, height, 1, mipMapCount, BindFlags.ShaderResource);
            return device.CreateTexture2D(desc, subresources);
        }
        finally
        {
            for (int i = 0; i < subresources.Length; i++)
            {
                if (subresources[i].DataPointer != IntPtr.Zero)
                    System.Runtime.InteropServices.Marshal.FreeHGlobal(subresources[i].DataPointer);
            }
        }
    }

    private static void GetSurfaceInfo(uint width, uint height, Format format, out int rowPitch, out int slicePitch)
    {
        if (IsBlockCompressed(format))
        {
            uint blockWide = Math.Max(1, (width + 3) / 4);
            uint blockHigh = Math.Max(1, (height + 3) / 4);
            uint bytesPerBlock = format switch
            {
                Format.BC1_UNorm or Format.BC1_UNorm_SRgb or Format.BC1_Typeless => 8,
                _ => 16
            };
            rowPitch = (int)(blockWide * bytesPerBlock);
            slicePitch = rowPitch * (int)blockHigh;
            return;
        }
        uint bpp = BitsPerPixel(format);
        rowPitch = (int)((width * bpp + 7) / 8);
        slicePitch = rowPitch * (int)height;
    }

    private static bool IsBlockCompressed(Format format) => format switch
    {
        Format.BC1_Typeless or Format.BC1_UNorm or Format.BC1_UNorm_SRgb => true,
        Format.BC2_Typeless or Format.BC2_UNorm or Format.BC2_UNorm_SRgb => true,
        Format.BC3_Typeless or Format.BC3_UNorm or Format.BC3_UNorm_SRgb => true,
        Format.BC4_Typeless or Format.BC4_UNorm or Format.BC4_SNorm => true,
        Format.BC5_Typeless or Format.BC5_UNorm or Format.BC5_SNorm => true,
        Format.BC6H_Typeless or Format.BC6H_Uf16 or Format.BC6H_Sf16 => true,
        Format.BC7_Typeless or Format.BC7_UNorm or Format.BC7_UNorm_SRgb => true,
        _ => false
    };

    private static uint BitsPerPixel(Format format) => format switch
    {
        Format.R8G8B8A8_UNorm or Format.R8G8B8A8_UNorm_SRgb or Format.B8G8R8A8_UNorm or Format.B8G8R8A8_UNorm_SRgb => 32,
        Format.B8G8R8X8_UNorm or Format.B8G8R8X8_UNorm_SRgb => 32,
        Format.R8_UNorm => 8,
        Format.R16_UNorm => 16,
        _ => 32
    };

    private static Format FourCCToFormat(uint fourCC, uint pfFlags, uint rgbBitCount, uint rMask, uint gMask, uint bMask, uint aMask)
    {
        const uint DDPF_FOURCC = 0x4;
        const uint DDPF_RGB = 0x40;
        const uint DDPF_LUMINANCE = 0x20000;
        if ((pfFlags & DDPF_FOURCC) != 0)
        {
            if (fourCC == MakeFourCC("DXT1")) return Format.BC1_UNorm;
            if (fourCC == MakeFourCC("DXT3")) return Format.BC2_UNorm;
            if (fourCC == MakeFourCC("DXT5")) return Format.BC3_UNorm;
            if (fourCC == MakeFourCC("ATI1") || fourCC == MakeFourCC("BC4U")) return Format.BC4_UNorm;
            if (fourCC == MakeFourCC("BC4S")) return Format.BC4_SNorm;
            if (fourCC == MakeFourCC("ATI2") || fourCC == MakeFourCC("BC5U")) return Format.BC5_UNorm;
            if (fourCC == MakeFourCC("BC5S")) return Format.BC5_SNorm;
        }
        if ((pfFlags & DDPF_RGB) != 0)
        {
            if (rgbBitCount == 32 && rMask == 0x00ff0000 && gMask == 0x0000ff00 && bMask == 0x000000ff && aMask == 0xff000000) return Format.B8G8R8A8_UNorm;
            if (rgbBitCount == 32 && rMask == 0x000000ff && gMask == 0x0000ff00 && bMask == 0x00ff0000 && aMask == 0xff000000) return Format.R8G8B8A8_UNorm;
        }
        if ((pfFlags & DDPF_LUMINANCE) != 0)
        {
            if (rgbBitCount == 8) return Format.R8_UNorm;
        }
        return Format.Unknown;
    }

    private static uint MakeFourCC(string s) => (uint)s[0] | ((uint)s[1] << 8) | ((uint)s[2] << 16) | ((uint)s[3] << 24);
    private static uint ReadU32(byte[] d, int o) => BitConverter.ToUInt32(d, o);

    public static bool HasAlpha(byte[] dds)
    {
        if (dds == null || dds.Length < 128) return false;
        if (ReadU32(dds, 0) != 0x20534444) return false;
        uint pfFlags = ReadU32(dds, 80);
        uint fourCC = ReadU32(dds, 84);
        uint aMask = ReadU32(dds, 104);
        const uint DDPF_ALPHAPIXELS = 0x1;
        const uint DDPF_FOURCC = 0x4;
        if ((pfFlags & DDPF_ALPHAPIXELS) != 0 && aMask != 0) return true;
        if ((pfFlags & DDPF_FOURCC) != 0)
        {
            if (fourCC == MakeFourCC("DXT2") || fourCC == MakeFourCC("DXT3") || fourCC == MakeFourCC("DXT4") || fourCC == MakeFourCC("DXT5")) return true;
            if (fourCC == MakeFourCC("DX10") && dds.Length >= 148)
            {
                uint dxgi = ReadU32(dds, 128);
                return dxgi == (uint)Format.BC2_UNorm || dxgi == (uint)Format.BC3_UNorm || dxgi == (uint)Format.BC7_UNorm || dxgi == (uint)Format.B8G8R8A8_UNorm || dxgi == (uint)Format.R8G8B8A8_UNorm;
            }
        }
        return false;
    }
}
