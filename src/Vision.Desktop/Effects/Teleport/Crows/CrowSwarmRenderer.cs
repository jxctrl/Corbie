using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using OpenCvSharp;

using Vision.Desktop.Gpu;
using Vision.Desktop.Video;

using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace Vision.Desktop.Effects.Teleport.Crows;

[StructLayout(LayoutKind.Sequential)]
public struct CrowFrameConstants
{
    public Vector4 Proj;
    public Vector4 Timing;
    public Vector4 Light;
    public Vector4 Scene;
    public Vector4 Screen;
    public Vector4 Dissolve;
}

/// <summary>
/// Direct3D 11 renderer for the crow swarm. Crows and feathers are drawn with hardware instancing
/// (two levels of detail, per-crow motion-blur samples) into a 4x MSAA HDR accumulation target,
/// then one full-screen pass composites the dissolving person, the room, the grade and the birds.
/// </summary>
public sealed class CrowSwarmRenderer : IDisposable
{
    private const int W = OutputFormat.Width;
    private const int H = OutputFormat.Height;
    private const uint Samples = 4;

    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;

    private readonly ID3D11VertexShader _crowVs;
    private readonly ID3D11PixelShader _crowPs;
    private readonly ID3D11VertexShader _fullVs;
    private readonly ID3D11PixelShader _compositePs;
    private readonly ID3D11InputLayout _layout;
    private readonly ID3D11BlendState _additive;
    private readonly ID3D11BlendState _opaque;
    private readonly ID3D11RasterizerState _rasterizer;
    private readonly ID3D11DepthStencilState _noDepth;
    private readonly ID3D11SamplerState _sampler;
    private readonly ID3D11Buffer _constants;

    private readonly Mesh _crowHigh;
    private readonly Mesh _crowLow;
    private readonly Mesh _feather;
    private ID3D11Buffer? _instances;
    private int _instanceCapacity;

    private readonly Texture _scene;
    private readonly Texture _person;
    private readonly Texture _mask;
    private readonly Texture _time;
    private readonly ID3D11Texture2D _crowMsaa;
    private readonly ID3D11RenderTargetView _crowMsaaRtv;
    private readonly Texture _crowResolved;
    private readonly ID3D11Texture2D _output;
    private readonly ID3D11RenderTargetView _outputRtv;
    private readonly ID3D11Texture2D _staging;

    private readonly Mat _bgra = new(H, W, MatType.CV_8UC4);
    private readonly Mat _readback = new(H, W, MatType.CV_8UC4);
    private CrowInstance[] _upload = new CrowInstance[1024];

    private CrowSwarmRenderer(ID3D11Device device, ID3D11DeviceContext context, string adapter)
    {
        _device = device;
        _context = context;
        AdapterName = adapter;

        var crowVs = Compile("VSCrow", "vs_5_0");
        _crowVs = device.CreateVertexShader(crowVs);
        _crowPs = device.CreatePixelShader(Compile("PSCrow", "ps_5_0"));
        _fullVs = device.CreateVertexShader(Compile("VSFull", "vs_5_0"));
        _compositePs = device.CreatePixelShader(Compile("PSComposite", "ps_5_0"));

        _layout = device.CreateInputLayout(
        [
            new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0, InputClassification.PerVertexData, 0),
            new InputElementDescription("NORMAL", 0, Format.R32G32B32_Float, 12, 0, InputClassification.PerVertexData, 0),
            new InputElementDescription("TEXCOORD", 0, Format.R32G32B32A32_Float, 24, 0, InputClassification.PerVertexData, 0),
            new InputElementDescription("INST", 0, Format.R32G32B32A32_Float, 0, 1, InputClassification.PerInstanceData, 1),
            new InputElementDescription("INST", 1, Format.R32G32B32A32_Float, 16, 1, InputClassification.PerInstanceData, 1),
            new InputElementDescription("INST", 2, Format.R32G32B32A32_Float, 32, 1, InputClassification.PerInstanceData, 1),
            new InputElementDescription("INST", 3, Format.R32G32B32A32_Float, 48, 1, InputClassification.PerInstanceData, 1),
            new InputElementDescription("INST", 4, Format.R32G32B32A32_Float, 64, 1, InputClassification.PerInstanceData, 1),
        ], crowVs);

        _additive = device.CreateBlendState(new BlendDescription(Blend.One, Blend.One));
        _opaque = device.CreateBlendState(BlendDescription.Opaque);
        _rasterizer = device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid)
        {
            MultisampleEnable = true,
            DepthClipEnable = true,
        });
        _noDepth = device.CreateDepthStencilState(DepthStencilDescription.None);
        _sampler = device.CreateSamplerState(SamplerDescription.LinearClamp);
        _constants = device.CreateBuffer(new BufferDescription(
            (uint)Unsafe.SizeOf<CrowFrameConstants>(), BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write));

        _crowHigh = new Mesh(device, CrowMesh.BuildCrow(true));
        _crowLow = new Mesh(device, CrowMesh.BuildCrow(false));
        _feather = new Mesh(device, CrowMesh.BuildFeather());

        _scene = new Texture(device, W, H, Format.B8G8R8A8_UNorm);
        _person = new Texture(device, W, H, Format.B8G8R8A8_UNorm);
        _mask = new Texture(device, W, H, Format.R8_UNorm);
        _time = new Texture(device, CrowFlock.MapWidth, CrowFlock.MapHeight, Format.R32_Float);

        _crowMsaa = device.CreateTexture2D(new Texture2DDescription
        {
            Width = W,
            Height = H,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.R16G16B16A16_Float,
            SampleDescription = new SampleDescription(Samples, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget,
        });
        _crowMsaaRtv = device.CreateRenderTargetView(_crowMsaa);
        _crowResolved = new Texture(device, W, H, Format.R16G16B16A16_Float);

        _output = device.CreateTexture2D(new Texture2DDescription
        {
            Width = W,
            Height = H,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget,
        });
        _outputRtv = device.CreateRenderTargetView(_output);
        _staging = device.CreateTexture2D(new Texture2DDescription
        {
            Width = W,
            Height = H,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            CPUAccessFlags = CpuAccessFlags.Read,
        });
    }

    public string AdapterName { get; }

    public double LastMs { get; private set; }

    public static CrowSwarmRenderer? TryCreate(out string? error)
    {
        error = null;
        var adapter = GpuAdapters.CreateHighPerformanceAdapter();
        try
        {
            var result = D3D11.D3D11CreateDevice(
                adapter,
                adapter is null ? DriverType.Hardware : DriverType.Unknown,
                DeviceCreationFlags.BgraSupport,
                [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0],
                out ID3D11Device? device,
                out ID3D11DeviceContext? context);
            if (result.Failure || device is null || context is null)
            {
                error = $"D3D11CreateDevice failed: {result}";
                return null;
            }

            string name = adapter?.Description1.Description ?? "default GPU";
            try
            {
                return new CrowSwarmRenderer(device, context, name);
            }
            catch
            {
                context.Dispose();
                device.Dispose();
                throw;
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
        finally
        {
            adapter?.Dispose();
        }
    }

    public void UploadTimeMap(float[] timeMap) => _time.Upload(_context, timeMap, CrowFlock.MapWidth * sizeof(float));

    /// <summary>
    /// Renders the effect. <paramref name="scene"/> (BGR) is the room without the person and receives the result.
    /// </summary>
    public void Render(Mat scene, Mat person, Mat mask8, in CrowFrameConstants constants,
        List<CrowInstance> high, List<CrowInstance> low, List<CrowInstance> feathers)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();

        Cv2.CvtColor(scene, _bgra, ColorConversionCodes.BGR2BGRA);
        _scene.Upload(_context, _bgra);
        Cv2.CvtColor(person, _bgra, ColorConversionCodes.BGR2BGRA);
        _person.Upload(_context, _bgra);
        _mask.Upload(_context, mask8);

        var mapped = _context.Map(_constants, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        unsafe
        {
            Unsafe.Write(mapped.DataPointer.ToPointer(), constants);
        }
        _context.Unmap(_constants, 0);

        int total = high.Count + low.Count + feathers.Count;
        if (total > 0)
            UploadInstances(high, low, feathers, total);

        var viewport = new Viewport(0, 0, W, H, 0, 1);
        _context.RSSetViewport(viewport);
        _context.RSSetState(_rasterizer);
        _context.OMSetDepthStencilState(_noDepth);
        _context.VSSetConstantBuffer(0, _constants);
        _context.PSSetConstantBuffer(0, _constants);
        _context.PSSetSampler(0, _sampler);

        _context.ClearRenderTargetView(_crowMsaaRtv, new Color4(0, 0, 0, 0));
        if (total > 0)
        {
            _context.OMSetRenderTargets(_crowMsaaRtv);
            _context.OMSetBlendState(_additive);
            _context.IASetInputLayout(_layout);
            _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            _context.VSSetShader(_crowVs);
            _context.PSSetShader(_crowPs);
            _context.PSSetShaderResource(2, _mask.View);
            _context.PSSetShaderResource(3, _time.View);
            _context.IASetVertexBuffer(1, _instances!, CrowInstance.Stride, 0);

            uint start = 0;
            Draw(_crowHigh, high.Count, ref start);
            Draw(_crowLow, low.Count, ref start);
            Draw(_feather, feathers.Count, ref start);
        }

        _context.OMSetRenderTargets((ID3D11RenderTargetView)null!);
        _context.ResolveSubresource(_crowResolved.Resource, 0, _crowMsaa, 0, Format.R16G16B16A16_Float);

        _context.OMSetRenderTargets(_outputRtv);
        _context.OMSetBlendState(_opaque);
        _context.IASetInputLayout(null);
        _context.VSSetShader(_fullVs);
        _context.PSSetShader(_compositePs);
        _context.PSSetShaderResource(0, _scene.View);
        _context.PSSetShaderResource(1, _person.View);
        _context.PSSetShaderResource(2, _mask.View);
        _context.PSSetShaderResource(3, _time.View);
        _context.PSSetShaderResource(4, _crowResolved.View);
        _context.Draw(3, 0);

        _context.OMSetRenderTargets((ID3D11RenderTargetView)null!);
        _context.PSSetShaderResource(4, null!);
        _context.CopyResource(_staging, _output);

        var read = _context.Map(_staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            int rowBytes = W * 4;
            long step = _readback.Step();
            for (int y = 0; y < H; y++)
            {
                unsafe
                {
                    Buffer.MemoryCopy(
                        (byte*)read.DataPointer + (long)y * read.RowPitch,
                        (byte*)_readback.Data + y * step,
                        rowBytes, rowBytes);
                }
            }
        }
        finally
        {
            _context.Unmap(_staging, 0);
        }
        Cv2.CvtColor(_readback, scene, ColorConversionCodes.BGRA2BGR);

        LastMs = LastMs * 0.9 + System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds * 0.1;
    }

    private void Draw(Mesh mesh, int count, ref uint start)
    {
        if (count == 0) return;
        _context.IASetVertexBuffer(0, mesh.Vertices, CrowVertex.Stride, 0);
        _context.IASetIndexBuffer(mesh.Indices, Format.R16_UInt, 0);
        _context.DrawIndexedInstanced((uint)mesh.IndexCount, (uint)count, 0, 0, start);
        start += (uint)count;
    }

    private void UploadInstances(List<CrowInstance> high, List<CrowInstance> low, List<CrowInstance> feathers, int total)
    {
        if (_instances is null || _instanceCapacity < total)
        {
            _instances?.Dispose();
            _instanceCapacity = Math.Max(total, _instanceCapacity * 2);
            _instanceCapacity = Math.Max(_instanceCapacity, 2048);
            _instances = _device.CreateBuffer(new BufferDescription(
                (uint)(_instanceCapacity * CrowInstance.Stride), BindFlags.VertexBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write));
        }

        if (_upload.Length < total)
            _upload = new CrowInstance[Math.Max(total, _upload.Length * 2)];
        high.CopyTo(_upload, 0);
        low.CopyTo(_upload, high.Count);
        feathers.CopyTo(_upload, high.Count + low.Count);

        var mapped = _context.Map(_instances, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        unsafe
        {
            fixed (CrowInstance* source = _upload)
                Buffer.MemoryCopy(source, mapped.DataPointer.ToPointer(), (long)_instanceCapacity * CrowInstance.Stride, (long)total * CrowInstance.Stride);
        }
        _context.Unmap(_instances, 0);
    }

    private static byte[] Compile(string entry, string profile)
    {
        var result = Compiler.Compile(CrowShaders.Source, entry, "crows.hlsl", profile,
            out Blob? blob, out Blob? errors);
        try
        {
            if (result.Failure || blob is null)
                throw new InvalidOperationException($"Shader {entry} failed: {errors?.AsString() ?? result.ToString()}");
            return blob.AsBytes();
        }
        finally
        {
            blob?.Dispose();
            errors?.Dispose();
        }
    }

    public void Dispose()
    {
        _instances?.Dispose();
        _crowHigh.Dispose();
        _crowLow.Dispose();
        _feather.Dispose();
        _scene.Dispose();
        _person.Dispose();
        _mask.Dispose();
        _time.Dispose();
        _crowResolved.Dispose();
        _crowMsaaRtv.Dispose();
        _crowMsaa.Dispose();
        _outputRtv.Dispose();
        _output.Dispose();
        _staging.Dispose();
        _constants.Dispose();
        _sampler.Dispose();
        _noDepth.Dispose();
        _rasterizer.Dispose();
        _additive.Dispose();
        _opaque.Dispose();
        _layout.Dispose();
        _compositePs.Dispose();
        _fullVs.Dispose();
        _crowPs.Dispose();
        _crowVs.Dispose();
        _context.ClearState();
        _context.Dispose();
        _device.Dispose();
        _bgra.Dispose();
        _readback.Dispose();
    }

    private sealed class Mesh : IDisposable
    {
        public Mesh(ID3D11Device device, MeshData data)
        {
            Vertices = device.CreateBuffer(data.Vertices, BindFlags.VertexBuffer);
            Indices = device.CreateBuffer(data.Indices, BindFlags.IndexBuffer);
            IndexCount = data.Indices.Length;
        }

        public ID3D11Buffer Vertices { get; }
        public ID3D11Buffer Indices { get; }
        public int IndexCount { get; }

        public void Dispose()
        {
            Vertices.Dispose();
            Indices.Dispose();
        }
    }

    private sealed class Texture : IDisposable
    {
        private readonly int _height;

        public Texture(ID3D11Device device, int width, int height, Format format)
        {
            _height = height;
            Resource = device.CreateTexture2D(new Texture2DDescription
            {
                Width = (uint)width,
                Height = (uint)height,
                MipLevels = 1,
                ArraySize = 1,
                Format = format,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Default,
                BindFlags = BindFlags.ShaderResource,
            });
            View = device.CreateShaderResourceView(Resource);
        }

        public ID3D11Texture2D Resource { get; }
        public ID3D11ShaderResourceView View { get; }

        public void Upload(ID3D11DeviceContext context, Mat image)
        {
            context.UpdateSubresource(Resource, 0, null, image.Data, (uint)image.Step(), (uint)(image.Step() * _height));
        }

        public unsafe void Upload(ID3D11DeviceContext context, float[] data, int rowPitch)
        {
            fixed (float* pointer = data)
                context.UpdateSubresource(Resource, 0, null, (IntPtr)pointer, (uint)rowPitch, (uint)(rowPitch * _height));
        }

        public void Dispose()
        {
            View.Dispose();
            Resource.Dispose();
        }
    }
}
