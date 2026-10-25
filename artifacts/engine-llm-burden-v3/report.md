# LLM burden reduction v3

Base: engine ff95dcb. Items execute in order; evaluation tasks/harness and limits are unchanged.

1. Local physics diagnostics: unchanged bounds/contact checks; input and body vectors report raw values/ranges, contact overflow reports actual count/body ids, World Step reports tick/substep/active profile. Guide covers supported mass ratio, game-owned damping, friction/restitution and shape/profile choices. Primary verification: `eng/verify-burden-physics.ps1`, item1-run04: Build passed; invalid impulse and late drift report local details and preserve identical Save bytes; 36 contacts refused at the unchanged maximum 32 with active profile and retained state. Runs 02/03 preserve failed fixture attempts (initial fixture did not select the friction solver); production checks were not changed to pass the fixture.
