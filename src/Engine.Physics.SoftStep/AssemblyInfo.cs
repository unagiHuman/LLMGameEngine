using System.Runtime.CompilerServices;

// The probe reads internal state for diagnostics only (no behaviour depends on it).
[assembly: InternalsVisibleTo("Engine.Physics.SoftStep.Probe")]
[assembly: InternalsVisibleTo("Engine.Physics.SoftStep.SessionProbe")]
