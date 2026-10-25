# Engine LLM friction improvements

Base: c2e6939. Workorder items 1–7, in order. No evaluation tasks, reference answers, limits or baseline changes.

## 1. Source-free API index

Export emits metadata-derived api-index.json / api-index.md and XML summaries, profile mapping and a getting-started guide. Source snapshots are hashed for provenance but are not copied. Existing optional sources metadata is retained for manifest compatibility. XML generation suppresses only the newly introduced missing-comment warning CS1591; existing compiler errors and warnings-as-errors stay enabled.

Validation: fixed Windows CoreCLR generator Build passed (0 warnings/errors). Metadata index check passed (10,115 entries) for InputActionMap / RenderSceneBuilder, XML summary presence, and exclusion of private types / sources. Initial wrong-profile restore and XML parameter-comment failures retained; corrected without lock changes. Full export verification follows at publication.
