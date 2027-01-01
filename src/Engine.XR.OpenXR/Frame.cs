using Engine.Rendering.Vulkan;
using V = Silk.NET.Vulkan;
using Silk.NET.OpenXR;
using T = Silk.NET.OpenXR.StructureType;

namespace Engine.XR.OpenXR;

public sealed unsafe partial class OpenXRHost
{
    const ViewConfigurationType Stereo = ViewConfigurationType.PrimaryStereo;
    static partial void Frame(string shaders, IXRApplication application)
    {
        string S(string s) => Path.Combine(shaders, s);
        var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("forward.frag.spv"), S("shadow.vert.spv"), S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"));
#if ENGINE_ANDROID
        var backend = application.CreateRecorder(requested);
        backend.XrInstanceExtensions = instanceExtensions;
#else
        var backend = application.CreateRecorder(requested.Except(new[] { "VK_KHR_external_memory_win32", "VK_KHR_swapchain" }).ToArray());
#endif
        backend.RequestXrFoveation = level != 0 && backend.SupportsXrShading;
        backend.RequestXrDensity = meta;
        backend.RequestXrMultiview = application is IXRMultiviewApplication &&
            Environment.GetEnvironmentVariable("ENGINE_XR_MULTIVIEW") != "0";
#if ENGINE_ANDROID
        // The OpenXR compositor owns presentation. No Android Surface or window presenter.
        var renderer = ForwardRenderer.CreateWindowRenderer(paths, 960, 540, backend, WindowPresentPath.SeparateDevice);
#else
        var renderer = ForwardRenderer.CreateWindowRenderer(paths, 960, 540, backend, WindowPresentPath.RendererDevice);
#endif
        try
        {
            var vi = renderer.RecorderInstance; var pd = renderer.RecorderPhysicalDevice; var d = renderer.RecorderDevice;
            var info = renderer.DeviceInfo;
            Console.WriteLine($"engine {typeof(ForwardRenderer).Assembly.GetName().Name} {info.Name} {info.ApiVersion} queue={info.QueueFamily}/0 {string.Join(' ', info.EnabledExtensions)}");
            nint want;
            Check(((delegate* unmanaged<Instance, ulong, nint, nint*, Result>)Fn("xrGetVulkanGraphicsDeviceKHR"))(inst, system, vi.Handle, &want), "physical");
            Console.WriteLine($"xr GPU=0x{want:x} engine=0x{pd.Handle:x}");
            if (mode == "fail-gpu" || want != pd.Handle) throw new Exception("GPU mismatch");
            var bind = new GraphicsBindingVulkanKHR { Type = T.GraphicsBindingVulkanKhr, Instance = new(vi.Handle), PhysicalDevice = new(pd.Handle), Device = new(d.Handle), QueueFamilyIndex = info.QueueFamily };
            var ci = new SessionCreateInfo { Type = T.SessionCreateInfo, SystemId = system, Next = &bind };
            application.Initialize(renderer);
            int runs = mode == "restart" ? 2 : 1;
            for (int i = 0; i < runs; i++)
            {
                Session session;
                Check(x.CreateSession(inst, &ci, &session), "xrCreateSession");
                Console.WriteLine($"session-start={i}");
                try { Run(session, renderer, application); }
                finally { Check(x.DestroySession(session), "destroy session"); }
                Console.WriteLine($"session-closed={i}");
            }
        }
        finally { try { application.Shutdown(); } finally { renderer.Dispose(); Console.WriteLine(renderer.Resources()); } }
    }
    static void DestroySpace(Space space)
    {
        if (space.Handle == 0) return;
        var result = x.DestroySpace(space);
        if (result == Result.Success) Console.WriteLine($"released-space={space.Handle:X16}");
        Cleanup(result, "destroy space");
    }
    static void Cleanup(Result result, string operation)
    {
        if (result != Result.Success) Console.Error.WriteLine($"XR cleanup failed {operation}: {result}");
    }
    static XRCamera Camera(View view, ViewConfigurationView config, ResolutionControl quality)
    {
        var f = view.Fov;
        return new(ToPose(view.Pose), f.AngleLeft, f.AngleRight, f.AngleDown, f.AngleUp,
            checked((int)quality.Size(config.RecommendedImageRectWidth)), checked((int)quality.Size(config.RecommendedImageRectHeight)));
    }
    static XRPose ToPose(Posef pose) => new(new(pose.Position.X, pose.Position.Y, pose.Position.Z),
        new(pose.Orientation.X, pose.Orientation.Y, pose.Orientation.Z, pose.Orientation.W));
    static void Run(Session s, ForwardRenderer renderer, IXRApplication application)
    {
        using var hands = new Hands(); hands.Attach(s); bool focused = false; var cfg = stackalloc ViewConfigurationView[2];
        for (int i = 0; i < 2; i++) cfg[i] = new() { Type = T.ViewConfigurationView };
        uint n;
        Check(x.EnumerateViewConfigurationView(inst, system, Stereo, 2, &n, cfg), "view config");
        if (n != 2) throw new Exception("not stereo");
        long* formats = stackalloc long[128];
        Check(x.EnumerateSwapchainFormats(s, 128, &n, formats), "formats");
        var all = new Span<long>(formats, (int)n).ToArray();
        Console.WriteLine("formats " + string.Join(' ', all.Select(v => (V.Format)v)));
        long fmt = (long)V.Format.R8G8B8A8Srgb;
        if (!all.Contains(fmt)) throw new NotSupportedException("OpenXR requires RGBA8 sRGB for direct rendering");
        var rc = new ReferenceSpaceCreateInfo { Type = T.ReferenceSpaceCreateInfo, ReferenceSpaceType = ReferenceSpaceType.Local, PoseInReferenceSpace = new() { Orientation = new() { W = 1 } } };
        Space space; Space head = default;
        Check(x.CreateReferenceSpace(s, &rc, &space), "local space");
        var chains = new Swapchain[2]; var images = new SwapchainImageVulkanKHR[2][];
        try
        {
            rc.ReferenceSpaceType = ReferenceSpaceType.View;
            Check(x.CreateReferenceSpace(s, &rc, &head), "head space");
            Console.WriteLine($"owned-spaces={space.Handle:X16},{head.Handle:X16}");
            bool density = renderer.XrDensityEnabled;
            var quality = new ResolutionControl(!density && application is not VulkanXRGame);
            var maps = new SwapchainImageFoveationVulkanFB[2][];
            var foveation = new SwapchainCreateInfoFoveationFB { Type = T.SwapchainCreateInfoFoveationFB,
                Flags = SwapchainCreateFoveationFlagsFB.FragmentDensityMapBitFB };
            var stereo = application as IXRMultiviewApplication;
            bool multiview = renderer.XrMultiviewEnabled && stereo?.SupportsMultiview == true &&
                cfg[0].RecommendedImageRectWidth == cfg[1].RecommendedImageRectWidth &&
                cfg[0].RecommendedImageRectHeight == cfg[1].RecommendedImageRectHeight;
            for (int i = 0; i < (multiview ? 1 : 2); i++)
            {
                var sc = new SwapchainCreateInfo
                {
                    Type = T.SwapchainCreateInfo,
                    Format = fmt,
                    UsageFlags = SwapchainUsageFlags.ColorAttachmentBit | SwapchainUsageFlags.TransferDstBit | SwapchainUsageFlags.TransferSrcBit,
                    Next = density ? &foveation : null,
                    Width = quality.Adaptive ? cfg[i].RecommendedImageRectWidth : quality.Size(cfg[i].RecommendedImageRectWidth),
                    Height = quality.Adaptive ? cfg[i].RecommendedImageRectHeight : quality.Size(cfg[i].RecommendedImageRectHeight),
                    ArraySize = multiview ? 2u : 1u,
                    SampleCount = 1,
                    MipCount = 1,
                    FaceCount = 1
                };
                var created = x.CreateSwapchain(s, &sc, ref chains[i]);
                if (multiview && created < 0)
                {
                    Console.WriteLine($"Array swapchain failed ({created}), retrying separate eyes");
                    multiview = false;
                    sc.ArraySize = 1;
                    chains[i] = default;
                    created = x.CreateSwapchain(s, &sc, ref chains[i]);
                }
                Check(created, "create swapchain");
                Check(x.EnumerateSwapchainImages(chains[i], 0, &n, null), "count");
                images[i] = new SwapchainImageVulkanKHR[n];
                for (int j = 0; j < n; j++) images[i][j].Type = T.SwapchainImageVulkanKhr;
                maps[i] = new SwapchainImageFoveationVulkanFB[n];
                fixed (SwapchainImageFoveationVulkanFB* m = maps[i])
                fixed (SwapchainImageVulkanKHR* p = images[i])
                {
                    if (density)
                        for (int j = 0; j < n; j++)
                        {
                            m[j].Type = T.SwapchainImageFoveationVulkanFB;
                            p[j].Next = m + j;
                        }
                    Check(x.EnumerateSwapchainImages(chains[i], n, &n, (SwapchainImageBaseHeader*)p), "images");
                    for (int j = 0; j < n; j++) p[j].Next = null;
                }
                if (density)
                {
                    if (maps[i].Any(m => m.Image == 0 || m.Width == 0 || m.Height == 0))
                        throw new InvalidOperationException("Missing runtime density map");
                    ApplyProfile(s, chains[i]);
                }
                Console.WriteLine($"eye{i} {sc.Width}x{sc.Height} images={n} format={(V.Format)fmt}");
            }
            Console.WriteLine($"XR multiview={multiview}");
            string source = density ? "MetaDensity" : renderer.XrRateTile.Width != 0 ? "VulkanVRS" : "Off";
            Console.WriteLine($"XR quality FFR={source} level={level} scale={quality.Percent} dynamic={quality.Adaptive}");
            var views = stackalloc View[2]; var pv = stackalloc CompositionLayerProjectionView[2];
#if !ENGINE_ANDROID
            bool skipped = false;
#endif
            bool running = false; int submitted = 0;
            var timer = System.Diagnostics.Stopwatch.StartNew();
#if ENGINE_ANDROID
            bool stopping = false, wasPaused = true;
            while (!stopping || timer.Elapsed.TotalSeconds < 3)
#else
            while (timer.Elapsed.TotalSeconds < Math.Max(90, limit / 10))
#endif
            {
                var ev = new EventDataBuffer { Type = T.EventDataBuffer };
                Result poll;
                while ((poll = x.PollEvent(inst, &ev)) == Result.Success)
                {
                    if (ev.Type == T.EventDataSessionStateChanged)
                    {
                        var change = (EventDataSessionStateChanged*)&ev;
                        if (change->Session.Handle != s.Handle) { ev = new() { Type = T.EventDataBuffer }; continue; }
                        var state = change->State;
                        if (state != SessionState.Focused && focused) application.Blur();
                        focused = state == SessionState.Focused; Console.WriteLine("state " + state);
                        if (state == SessionState.Ready && !running)
                        {
                            var begin = new SessionBeginInfo { Type = T.SessionBeginInfo, PrimaryViewConfigurationType = Stereo };
                            Console.WriteLine("calling xrBeginSession"); Check(x.BeginSession(s, &begin), "beginSession"); running = true;
                        }
                        if (state == SessionState.Stopping && running)
                        {
                            Check(x.EndSession(s), "endSession");
                            running = false; if (submitted >= limit) return;
                        }
#if ENGINE_ANDROID
                        if (state == SessionState.Exiting) return;
#endif
                        if (state is SessionState.LossPending or SessionState.Exiting) throw new Exception("lost");
                    }
                    ev = new() { Type = T.EventDataBuffer };
                }
                Check(poll, "poll");
#if ENGINE_ANDROID
                if (Destroyed)
                {
                    if (!running) return;
                    if (!stopping)
                    {
                        stopping = true;
                        timer.Restart();
                        Check(x.RequestExitSession(s), "requestExit");
                    }
                }
                if (Paused && !wasPaused) application.Blur();
                wasPaused = Paused;
#endif
                if (!running || submitted >= limit) { Thread.Sleep(5); continue; }
                var wait = new FrameWaitInfo { Type = T.FrameWaitInfo }; var fs = new FrameState { Type = T.FrameState };
                Check(x.WaitFrame(s, &wait, &fs), "wait");
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                double gpu = 0;
                var b = new FrameBeginInfo { Type = T.FrameBeginInfo };
                Check(x.BeginFrame(s, &b), "begin");
                var end = new FrameEndInfo { Type = T.FrameEndInfo, DisplayTime = fs.PredictedDisplayTime, EnvironmentBlendMode = EnvironmentBlendMode.Opaque };
                var layer = new CompositionLayerProjection { Type = T.CompositionLayerProjection, Space = space, ViewCount = 2, Views = pv };
                var ptr = (CompositionLayerBaseHeader*)&layer;
#if !ENGINE_ANDROID
                bool skip = (mode is "exercise" or "restart") && submitted == 3 && !skipped;
                if (skip) { skipped = true; Console.WriteLine("exercise: empty frame"); }
#else
                bool skip = Paused;
#endif
                try
                {
                    if (fs.ShouldRender != 0 && !skip)
                    {
                        var loc = new ViewLocateInfo { Type = T.ViewLocateInfo, DisplayTime = fs.PredictedDisplayTime, Space = space, ViewConfigurationType = Stereo };
                        var vs = new ViewState { Type = T.ViewState };
                        for (int i = 0; i < 2; i++) views[i] = new() { Type = T.View };
                        Check(x.LocateView(s, &loc, &vs, 2, &n, views), "locate");
                        if (n == 2 && ((int)vs.ViewStateFlags & 3) == 3)
                        {
                            var input = hands.Read(s, space, end.DisplayTime, focused, submitted);
                            var left = views[0]; var right = views[1];
                            var location = new SpaceLocation { Type = T.SpaceLocation };
                            Check(x.LocateSpace(head, space, end.DisplayTime, &location), "locate head");
                            if (mode is "exercise" or "restart")
                            {
                                float move = .12f * MathF.Sin(submitted * .12f);
                                location.Pose.Position.X += move; left.Pose.Position.X += move; right.Pose.Position.X += move;
                                if (submitted == 28) { application.Blur(); Array.Clear(input); }
                            }
                            var frame = new XRFrame(end.DisplayTime, focused, Camera(left, cfg[0], quality), Camera(right, cfg[1], quality), input[0], input[1]) { TrackedHead = ((int)location.LocationFlags & 3) == 3 ? ToPose(location.Pose) : null };
                            application.Update(frame);
                            hands.Vibrate(s, 0, frame.LeftPulse);
                            hands.Vibrate(s, 1, frame.RightPulse);
#if !ENGINE_ANDROID
                            Console.WriteLine($"head={frame.Head.Position} left={input[0]?.Aim.Position} right={input[1]?.Aim.Position}");
#endif

#if !ENGINE_ANDROID
                            Console.WriteLine($"time={end.DisplayTime} period={fs.PredictedDisplayPeriod} flags={vs.ViewStateFlags}");
#endif
                            for (int i = 0; i < (multiview ? 1 : 2); i++)
                            {
                                var a = new SwapchainImageAcquireInfo { Type = T.SwapchainImageAcquireInfo };
                                var w = new SwapchainImageWaitInfo { Type = T.SwapchainImageWaitInfo, Timeout = long.MaxValue };
                                var r = new SwapchainImageReleaseInfo { Type = T.SwapchainImageReleaseInfo };
                                uint idx;
                                Check(x.AcquireSwapchainImage(chains[i], &a, &idx), "acquire");
                                var result = x.WaitSwapchainImage(chains[i], &w);
                                if (result != Result.Success) throw new Exception("wait image " + result);
                                var im = images[i][idx].Image;
                                try
                                {
                                    if (mode == "fail-eye" && (multiview || i == 1)) throw new InvalidOperationException("Injected right eye failure");
                                    var camera = i == 0 ? frame.Left : frame.Right;
                                    if (multiview) stereo!.RenderStereo(frame.Left, frame.Right);
                                    else application.RenderEye(i, camera);
                                    byte[]? pixels = renderer.DrawXrEye(new V.Image(im), (uint)camera.Width, (uint)camera.Height, (V.Format)fmt, submitted == limit - 1, multiview,
                                        new XrShading(level, renderer.XrRateTile, new V.Image(maps[i][idx].Image),
                                            quality.Adaptive ? new(cfg[i].RecommendedImageRectWidth, cfg[i].RecommendedImageRectHeight) : default));
                                    gpu += renderer.XrGpuMs;
                                    if (pixels != null)
                                    {
                                        if (multiview)
                                        {
                                            int half = pixels.Length / 2;
                                            application.Capture(0, camera.Width, camera.Height, pixels[..half]);
                                            application.Capture(1, camera.Width, camera.Height, pixels[half..]);
                                        }
                                        else application.Capture(i, camera.Width, camera.Height, pixels);
                                    }
                                }
                                finally
                                {
                                    Check(x.ReleaseSwapchainImage(chains[i], &r), "release");
                                }
#if !ENGINE_ANDROID
                                Console.WriteLine($"eye{i} x={views[i].Pose.Position.X} index={idx} VkImage=0x{im:x} released");
#endif
                            }
                            for (int i = 0; i < 2; i++)
                            {
                                pv[i] = new() { Type = T.CompositionLayerProjectionView, Pose = views[i].Pose, Fov = views[i].Fov, SubImage = new() { Swapchain = chains[multiview ? 0 : i], ImageArrayIndex = multiview ? (uint)i : 0u, ImageRect = new() { Extent = new() { Width = (int)quality.Size(cfg[i].RecommendedImageRectWidth), Height = (int)quality.Size(cfg[i].RecommendedImageRectHeight) } } } };
                            }
                            end.LayerCount = 1; end.Layers = &ptr;
                        }
                    }
                }
                catch { x.EndFrame(s, &end); throw; }
                var res = x.EndFrame(s, &end); Check(res, "xrEndFrame");
                double duration = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
#if !ENGINE_ANDROID
                Console.WriteLine($"xrEndFrame layers={end.LayerCount} {res}");
#endif
                if (end.LayerCount > 0 && res == Result.Success)
                {
#if ENGINE_ANDROID
                    if (submitted % 360 == 0)
#endif
                    Console.WriteLine(FormattableString.Invariant($"XR timing frame={submitted} scale={quality.Percent} gpu={gpu:F4} work={duration:F4} period={fs.PredictedDisplayPeriod}"));
                    submitted++;
                    if (focused && submitted < limit) quality.Observe(gpu, fs.PredictedDisplayPeriod);
                    if (submitted == limit) { Console.WriteLine("xrStatus=" + application.Status()); Check(x.RequestExitSession(s), "requestExit"); }
                }
            }
            throw new Exception("timeout submitted=" + submitted);
        }
        finally
        {
            try { if (application is not VulkanXRGame) renderer.DrawExternalFrame(); }
            finally
            {
                foreach (var chain in chains) if (chain.Handle != 0) Cleanup(x.DestroySwapchain(chain), "destroy chain");
                DestroySpace(head);
                DestroySpace(space);
            }
        }
    }
}
