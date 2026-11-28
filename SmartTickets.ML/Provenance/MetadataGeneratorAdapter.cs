using System.Threading.Tasks;

namespace SmartTickets.ML.Provenance
{
    internal class MetadataGeneratorAdapter : IMetadataGenerator
    {
        public Task<(string RawMetadataFileSha256, string CanonicalMetadataSha256, string RecordedMetadataSha256)> GenerateAndPersistMetadataAsync(object metadataObject, string path)
        {
            return MetadataGenerator.GenerateAndPersistMetadataAsync(metadataObject, path);
        }
    }
}
