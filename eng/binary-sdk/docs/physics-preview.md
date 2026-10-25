# Physics preview

First run [headless PhysicsPreview.Run(world, ticks)](../examples/physics-preview/README.md) on the proposed World. It uses production Step on an owned saved clone, reports per-body speed/contact/bounds observations and the first failure tick/diagnostic, and preserves the original World. Use the same per-tick inputs as your game; inspect the sample scope before treating a maximum as a safety proof.

See [preflight and supported combinations](getting-started.md#physics-preflight-and-profile-combinations) and [adjustment diagnostics](physics-adjustment-guide.md). Limits and real Step behavior are unchanged.
