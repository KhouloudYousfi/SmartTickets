using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Training.Pipelines;

namespace SmartTickets.ML.Utilities;

/// <summary>
/// Computes stable schema identities for model input contracts.
/// </summary>
public static class FeatureSchemaVersioning
{
    /// <summary>
    /// Computes the schema version for the given ML input type.
    /// Returns a deterministic positive integer derived from property names and types.
    /// </summary>
    public static int GetVersion(Type inputType)
    {
        return GetVersion(GetContractDescriptors(inputType));
    }

    public static int GetVersion(IEnumerable<string> contractDescriptors)
    {
        ArgumentNullException.ThrowIfNull(contractDescriptors);

        var schemaDescriptor = string.Join(";", contractDescriptors);
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(schemaDescriptor));
        var version = BinaryPrimitives.ReadInt32LittleEndian(hashBytes);
        if (version == 0 || version == int.MinValue)
        {
            version = 1;
        }

        return Math.Abs(version);
    }

    public static string GetHash(Type inputType)
    {
        return GetHash(GetContractDescriptors(inputType));
    }

    public static string GetHash(IEnumerable<string> contractDescriptors)
    {
        ArgumentNullException.ThrowIfNull(contractDescriptors);

        var schemaDescriptor = string.Join(";", contractDescriptors);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(schemaDescriptor)));
    }

    /// <summary>
    /// Computes the schema version for the specified ML input generic type.
    /// </summary>
    public static int GetVersion<T>() => GetVersion(typeof(T));

    private static IEnumerable<string> GetContractDescriptors(Type inputType)
    {
        ArgumentNullException.ThrowIfNull(inputType);

        return inputType == typeof(SlaRiskData)
            ? SlaRiskPipeline.GetModelInputContractDescriptors()
            : inputType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(property => property.CanRead)
                .OrderBy(property => property.Name)
                .Select(property => $"{property.PropertyType.FullName}:{property.Name}")
                .ToArray();
    }
}
