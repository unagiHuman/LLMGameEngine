# Large mutable physics development SDK10

The factory is `Generated.__GAME__.PhysicsLargeMutableGame`. Choose `Large1000` or `Large4000` and an explicit `Burst` or `NaturalSleep` recipe. Default scenes contain 1000 or 4000 bodies plus one Plane; the protected sentinel is included in the body count.

The runner accepts `--development-runner --game-profile large1000|large4000 --output <new-directory> --shaders <compiled-directory>` or `--cpu`. Optional startup arguments are `--large-recipe Burst|NaturalSleep`, `--large-initial-count N`, `--workers 1..32` (default4), and `--log-level play|test|detailed` (default test). `--snapshot <DEVHOST1>` restores the saved recipe, seed, profile and current count; the startup initial count applies only to a fresh scene. Explicit profile or recipe mismatches are rejected.

`spawn-batch 128|512|1000` commits the whole count in the next fixed Step. `spawn-split 128|512|1000` reserves the complete count and drains at most256 per Tick. `reset 1` clears to the protected sentinel. Delete, selection and impulse commands carry UUID, ECS index/generation and collider ID. Inspect returns aggregate capacities and one selected entity with schema field names.

LMUTGM01 stores one complete current Game within12MiB. DEVHOST1 keeps a bounded64 Tick/operation history; RIGSES37 retains the explicit large World/ECS profile. Fork and derived display tokens/cache are private accepted state; public saves own their bytes and Load performs complete canonical validation. Old SDK7 profiles/codecs are separate. The standalone project declares its build properties and absolute engine references; it does not depend on an enclosing engine `Directory.Build.props`.

CoreCLR supports actual Method reload. NativeAOT requires a rebuilt separate runner and saved restart. NativeAOT, other targets, direct GPU Present and sustained64Hz performance require separate verification.
