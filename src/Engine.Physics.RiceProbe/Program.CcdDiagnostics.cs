using System.Text.Json.Serialization;
using Engine.Physics.Grains;

[JsonSerializable(typeof(RiceCcdSubdivisionDiagnostics[]))]
internal partial class CcdDiagnosticJson : JsonSerializerContext { }
