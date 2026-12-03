using System.Text.Json.Serialization;
using Vitarish.Clinic.Application.Research;

namespace Vitarish.Clinic.Infrastructure.Research;

[JsonSerializable(typeof(ResearchApprovalProof[]))]
internal sealed partial class ResearchPublicationJsonContext : JsonSerializerContext;
