using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Engine.Rendering.Vulkan;

/// <summary>Bounded structural guard for W3/W4 compiler-owned shaders, not a SPIR-V validator.</summary>
internal sealed record SpirvAsset(string Path, string Sha256, uint[] Words)
{
    internal byte[] Encode()
    {
        var bytes=new byte[checked(Words.Length*4)];
        for(int i=0;i<Words.Length;i++)BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i*4,4),Words[i]);
        return bytes;
    }
    internal static SpirvAsset Read(string path, uint executionModel,long maximumBytes=1048576)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
            throw new InvalidDataException("SPIRV_SIZE: shader file does not exist: " + System.IO.Path.GetFullPath(path));
        if (info.Length < 20 || info.Length > maximumBytes || info.Length % 4 != 0)
            throw new InvalidDataException($"SPIRV_SIZE: shader={info.FullName}; bytes={info.Length}; expected 20..{maximumBytes} bytes aligned to 4 bytes.");
        byte[] bytes = ShaderProductLimits.Read(path,checked((int)maximumBytes));
        return Decode(bytes,executionModel,System.IO.Path.GetFullPath(path),maximumBytes);
    }
    internal static SpirvAsset Decode(byte[] bytes,uint executionModel,string provenance,long maximumBytes=1048576)
    {
        if(bytes.Length<20||bytes.Length>maximumBytes||bytes.Length%4!=0)throw new InvalidDataException("SPIRV_SIZE");
        var words = new uint[bytes.Length / 4];
        for (int i = 0; i < words.Length; i++)
            words[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i * 4, 4));
        if (words[0] != 0x07230203 || words[1] != 0x00010300 || words[3] == 0 || words[4] != 0)
            throw new InvalidDataException("SPIRV_HEADER: expected little-endian SPIR-V 1.3 and a nonzero id bound.");
        bool entryFound = false;
        for (int i = 5; i < words.Length;)
        {
            int count = (int)(words[i] >> 16);
            uint opcode = words[i] & 0xffff;
            if (count == 0 || count > words.Length - i)
                throw new InvalidDataException("SPIRV_INSTRUCTION: invalid instruction word count.");
            if (opcode == 15) // OpEntryPoint
            {
                if (count < 4) throw new InvalidDataException("SPIRV_ENTRY: incomplete entry point.");
                var name = new List<byte>();
                bool terminated = false;
                for (int j = i + 3; j < i + count && !terminated; j++)
                    for (int k = 0; k < 4; k++)
                    {
                        byte value = (byte)(words[j] >> (k * 8));
                        if (value == 0) { terminated = true; break; }
                        name.Add(value);
                    }
                if (!terminated) throw new InvalidDataException("SPIRV_ENTRY: missing entry-point name terminator.");
                if (words[i + 1] == executionModel && Encoding.UTF8.GetString(name.ToArray()) == "main")
                    entryFound = true;
            }
            i += count;
        }
        if (!entryFound) throw new InvalidDataException("SPIRV_ENTRY: required stage entry point main was not found.");
        if(ShaderIterationMarker.Contains(bytes)) ShaderReleaseGuard.Found(provenance);
        return new(provenance, Convert.ToHexStringLower(SHA256.HashData(bytes)), words);
    }
}
