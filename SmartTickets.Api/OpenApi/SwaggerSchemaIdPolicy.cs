namespace SmartTickets.Api.OpenApi;

public static class SwaggerSchemaIdPolicy
{
    public static string GetSchemaId(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        var fullName = type.FullName;
        if (string.IsNullOrWhiteSpace(fullName))
        {
            throw new InvalidOperationException(
                $"Cannot create a unique OpenAPI schema ID for CLR type '{type}'.");
        }

        return fullName;
    }
}
