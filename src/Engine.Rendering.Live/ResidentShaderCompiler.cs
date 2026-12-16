#if SHADER_DEVELOPMENT_WORKER
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.Live;

/// <summary>Bounded independent workers; every worker verifies and holds the same fixed toolchain.</summary>
internal sealed class ResidentShaderCompilerPool : IParallelShaderDevelopmentCompiler, IDisposable
{
    private readonly ConcurrentBag<ResidentShaderCompiler> available = new();
    private readonly SemaphoreSlim slots = new(4, 4);
    internal ResidentShaderCompilerPool(string root, string compilerPath, string workerPath)
    {
        try
        {
            for (int i = 0; i < 4; i++)
            {
                var worker = new ResidentShaderCompiler(root, compilerPath, workerPath);
                available.Add(worker);
                worker.Warm();
            }
        }
        catch { Dispose(); throw; }
    }
    public ShaderDevelopmentCompilerOutput Compile(string compilerPath, string source, string entry, string stage, int productMaximum, CancellationToken cancellation, Action? processStarted)
    {
        slots.Wait(cancellation);
        ResidentShaderCompiler? worker = null;
        try
        {
            if (!available.TryTake(out worker)) throw new InvalidOperationException("SHADER_DEV_WORKER_POOL");
            return worker.Compile(compilerPath, source, entry, stage, productMaximum, cancellation, processStarted);
        }
        finally { if (worker is not null) available.Add(worker); slots.Release(); }
    }
    public void Dispose()
    {
        while (available.TryTake(out var worker)) worker.Dispose();
        slots.Dispose();
    }
}

/// <summary>Single-owner, killable CoreCLR development transport for the fixed Slang compiler.</summary>
internal sealed class ResidentShaderCompiler : IShaderDevelopmentCompiler, IDisposable
{
    private readonly string compiler, executable;
    private readonly FileStream executableLock;
    private Process? process;
    private Task<string>? stderr;
    private bool disposed;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal ResidentShaderCompiler(string root, string compilerPath, string workerPath)
    {
        compiler = Path.GetFullPath(compilerPath); executable = Path.GetFullPath(workerPath);
        string receiptPath = Path.Combine(Path.GetDirectoryName(executable)!, "build-receipt.json");
        using var receipt = JsonDocument.Parse(File.ReadAllBytes(receiptPath)); var r = receipt.RootElement;
        if (r.GetProperty("workerAbi").GetInt32() != 1 || r.GetProperty("options").GetString() != "spirv;spirv_1_3;O0;column-major;global-recycle64;worker-v1")
            throw new RenderContractException("SHADER_DEV_WORKER_ID");
        executableLock = new FileStream(executable, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (Hash(executableLock) != r.GetProperty("bridgeSha256").GetString() ||
                HashFile(Path.Combine(root, "src/Engine.Rendering.Live.Native/slang-worker.cpp")) != r.GetProperty("sourceSha256").GetString())
                throw new RenderContractException("SHADER_DEV_WORKER_BYTES");
            using var toolchain = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "eng/shader-toolchain.json")));
            if (toolchain.RootElement.TryGetProperty("sdkBinaries", out var sdk) && sdk.GetBoolean())
            {
                // include/slang.h from the pinned Slang 2026.19 archive.
                if (r.GetProperty("headerSha256").GetString() != "33881f9c184d44d4a0ce8d2fb5ac1efab57d8b97593cd3c124abda984dcf82d1")
                    throw new RenderContractException("SHADER_DEV_WORKER_HEADER");
            }
            else
            {
                using var archive = ZipFile.OpenRead(Path.Combine(root, ".tools/downloads/slang-2026.19-windows-x86_64.zip"));
                var header = archive.GetEntry("include/slang.h") ?? throw new RenderContractException("SHADER_COMPILER_ARCHIVE");
                using var stream = header.Open();
                if (Hash(stream) != r.GetProperty("headerSha256").GetString()) throw new RenderContractException("SHADER_DEV_WORKER_HEADER");
            }
        }
        catch { executableLock.Dispose(); throw; }
    }

    private static string Hash(Stream s) => Convert.ToHexStringLower(SHA256.HashData(s));
    private static string HashFile(string path) { using var s = File.OpenRead(path); return Hash(s); }

    internal void Warm() => StartAsync(CancellationToken.None).GetAwaiter().GetResult();
    private async Task StartAsync(CancellationToken cancellation)
    {
        if (process is { HasExited: false }) return;
        Stop();
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(Path.Combine(Path.GetDirectoryName(compiler)!, "slang-compiler.dll"));
        process = Process.Start(start) ?? throw new IOException("SHADER_DEV_WORKER_START");
        stderr = process.StandardError.ReadToEndAsync();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation); deadline.CancelAfter(TimeSpan.FromSeconds(60));
        try { if (await ReadUInt32(process.StandardOutput.BaseStream, deadline.Token).ConfigureAwait(false) != 0x31575345) throw new IOException("SHADER_DEV_WORKER_PROTOCOL"); }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { Stop(); throw new RenderContractException("AUTHORING_COOK_TIMEOUT"); }
        catch { Stop(); throw; }
    }

    public ShaderDevelopmentCompilerOutput Compile(string compilerPath, string source, string entry, string stage, int productMaximum, CancellationToken cancellation, Action? processStarted)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(compilerPath), compiler)) throw new RenderContractException("SHADER_COMPILER_ID");
        cancellation.ThrowIfCancellationRequested();
        try { return CompileAsync(source, entry, stage, productMaximum, cancellation, processStarted).GetAwaiter().GetResult(); }
        catch { Stop(); throw; }
    }
    private async Task<ShaderDevelopmentCompilerOutput> CompileAsync(string source, string entry, string stage, int maximum, CancellationToken cancellation, Action? processStarted)
    {
        bool restart = process is null || process.HasExited;
        if (restart) { await StartAsync(cancellation).ConfigureAwait(false); processStarted?.Invoke(); }
        uint stageValue = stage switch { "vertex" => 1, "fragment" => 5, "compute" => 6, _ => throw new RenderContractException("SHADER_DEV_WORKER_STAGE") };
        byte[] input = await File.ReadAllBytesAsync(source, cancellation).ConfigureAwait(false);
        if (input.Length == 0 || input.Length > maximum) throw new RenderContractException("SHADER_PRODUCT_BUDGET");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation); deadline.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            Stream output = process!.StandardInput.BaseStream, response = process.StandardOutput.BaseStream;
            await WriteUInt32(output, checked((uint)maximum), deadline.Token).ConfigureAwait(false);
            await WriteUInt32(output, stageValue, deadline.Token).ConfigureAwait(false);
            await WriteBytes(output, Utf8.GetBytes(Path.GetDirectoryName(source)!), deadline.Token).ConfigureAwait(false);
            await WriteBytes(output, Utf8.GetBytes(source), deadline.Token).ConfigureAwait(false);
            await WriteBytes(output, input, deadline.Token).ConfigureAwait(false);
            await WriteBytes(output, Utf8.GetBytes(entry), deadline.Token).ConfigureAwait(false);
            await output.FlushAsync(deadline.Token).ConfigureAwait(false);
            uint status = await ReadUInt32(response, deadline.Token).ConfigureAwait(false);
            string log = Utf8.GetString(await ReadBytes(response, maximum, deadline.Token).ConfigureAwait(false));
            byte[] binary = await ReadBytes(response, maximum, deadline.Token).ConfigureAwait(false);
            byte[] reflection = await ReadBytes(response, maximum, deadline.Token).ConfigureAwait(false);
            if (status > 1) throw new RenderContractException("SHADER_DEV_WORKER_PRODUCT", log);
            if (status == 1 && (binary.Length != 0 || reflection.Length != 0)) throw new RenderContractException("SHADER_DEV_WORKER_PROTOCOL");
            return new(status == 0, log, binary, reflection);
        }
        catch (IOException) when (!cancellation.IsCancellationRequested && process is { } worker &&
            worker.WaitForExit(500) && worker.ExitCode == ShaderDevelopmentCooker.CompilerStackOverflowExitCode)
        {
            int exit = worker.ExitCode;
            Stop();
            return new(false, "Slang development worker exited with stack overflow (0xC00000FD).", [], [])
                { ProcessExitCode = exit };
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { throw new RenderContractException("AUTHORING_COOK_TIMEOUT"); }
    }
    private static async Task WriteUInt32(Stream stream, uint value, CancellationToken token)
    { byte[] b = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, value); await stream.WriteAsync(b, token).ConfigureAwait(false); }
    private static async Task WriteBytes(Stream stream, byte[] bytes, CancellationToken token)
    { await WriteUInt32(stream, checked((uint)bytes.Length), token).ConfigureAwait(false); await stream.WriteAsync(bytes, token).ConfigureAwait(false); }
    private static async Task<uint> ReadUInt32(Stream stream, CancellationToken token)
    { byte[] b = new byte[4]; await stream.ReadExactlyAsync(b, token).ConfigureAwait(false); return BinaryPrimitives.ReadUInt32LittleEndian(b); }
    private static async Task<byte[]> ReadBytes(Stream stream, int maximum, CancellationToken token)
    { uint size = await ReadUInt32(stream, token).ConfigureAwait(false); if (size > maximum) throw new RenderContractException("SHADER_PRODUCT_BUDGET"); byte[] b = new byte[(int)size]; await stream.ReadExactlyAsync(b, token).ConfigureAwait(false); return b; }
    private void Stop()
    {
        var p = process; process = null;
        if (p is null) return;
        try { if (!p.HasExited) { p.Kill(true); p.WaitForExit(); } } finally { p.Dispose(); stderr = null; }
    }
    public void Dispose() { if (disposed) return; disposed = true; Stop(); executableLock.Dispose(); }
}

#endif
