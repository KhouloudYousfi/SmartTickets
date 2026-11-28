using System.Threading.Tasks;

namespace SmartTickets.ML.Provenance
{
    public interface IMetadataGenerator
    {
        Task<(string RawMetadataFileSha256, string CanonicalMetadataSha256, string RecordedMetadataSha256)> GenerateAndPersistMetadataAsync(object metadataObject, string path);
    }
}
