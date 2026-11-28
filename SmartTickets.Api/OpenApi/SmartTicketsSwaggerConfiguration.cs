using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace SmartTickets.Api.OpenApi;

public static class SmartTicketsSwaggerConfiguration
{
    public static IServiceCollection AddSmartTicketsSwagger(this IServiceCollection services)
    {
        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "SmartTickets API",
                Version = "v1"
            });
            options.CustomSchemaIds(SwaggerSchemaIdPolicy.GetSchemaId);
            options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Description = "Paste the raw JWT access token. Swagger UI adds the Bearer prefix.",
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT"
            });
            options.OperationFilter<AuthorizeOperationFilter>();
            options.DocumentFilter<MinimalEndpointDocumentFilter>();
        });

        return services;
    }

    private sealed class AuthorizeOperationFilter : IOperationFilter
    {
        public void Apply(OpenApiOperation operation, OperationFilterContext context)
        {
            var metadata = context.ApiDescription.ActionDescriptor.EndpointMetadata;
            var authorization = metadata.OfType<IAuthorizeData>().ToArray();
            if (metadata.OfType<IAllowAnonymous>().Any() || authorization.Length == 0)
            {
                return;
            }

            var constraints = new List<string>();
            foreach (var item in authorization)
            {
                var roles = (item.Roles ?? string.Empty)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                if (roles.Length > 0)
                {
                    constraints.Add($"one of the following roles: {string.Join(", ", roles)}");
                }

                if (!string.IsNullOrWhiteSpace(item.Policy))
                {
                    constraints.Add($"authorization policy: {item.Policy}");
                }
            }

            var requirement = constraints.Count == 0
                ? "authenticated user"
                : $"authenticated user and {string.Join(" and ", constraints)}";
            operation.Description = string.IsNullOrWhiteSpace(operation.Description)
                ? $"Authorization: {requirement}."
                : $"{operation.Description}{Environment.NewLine}{Environment.NewLine}Authorization: {requirement}.";
            operation.Responses.TryAdd("401", new OpenApiResponse { Description = "Missing or invalid bearer token." });
            operation.Responses.TryAdd("403", new OpenApiResponse { Description = "The authenticated user does not satisfy the required role or policy." });
            operation.Security ??= new List<OpenApiSecurityRequirement>();
            operation.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecurityScheme
                {
                    Reference = new OpenApiReference
                    {
                        Type = ReferenceType.SecurityScheme,
                        Id = "Bearer"
                    }
                }] = Array.Empty<string>()
            });
        }
    }

    private sealed class MinimalEndpointDocumentFilter : IDocumentFilter
    {
        public void Apply(OpenApiDocument document, DocumentFilterContext context)
        {
            document.Tags ??= new List<OpenApiTag>();
            document.Tags.Add(new OpenApiTag { Name = "Health", Description = "Application health checks." });

            document.Paths["/api/health/ml"] = new OpenApiPathItem
            {
                Operations = { [OperationType.Get] = CreateMlHealthOperation() }
            };
        }

        private static OpenApiOperation CreateMlHealthOperation()
        {
            var operation = new OpenApiOperation
            {
                Tags = new List<OpenApiTag> { new() { Name = "Health" } },
                Summary = "Get ML health status",
                Description = "Public health-check endpoint. Returns the registered health-check status and entries; unhealthy checks produce HTTP 503.",
                Responses = new OpenApiResponses()
            };
            var entrySchema = new OpenApiSchema
            {
                Type = "object",
                Properties =
                {
                    ["status"] = new OpenApiSchema { Type = "string" },
                    ["description"] = new OpenApiSchema { Type = "string" },
                    ["duration"] = new OpenApiSchema { Type = "string" }
                }
            };
            var response = new OpenApiResponse
            {
                Description = "Health-check status and individual entries.",
                Content =
                {
                    ["application/json"] = new OpenApiMediaType
                    {
                        Schema = new OpenApiSchema
                        {
                            Type = "object",
                            Properties =
                            {
                                ["status"] = new OpenApiSchema { Type = "string" },
                                ["entries"] = new OpenApiSchema
                                {
                                    Type = "object",
                                    AdditionalProperties = entrySchema
                                }
                            }
                        }
                    }
                }
            };
            operation.Responses.Add("200", response);
            operation.Responses.Add("503", new OpenApiResponse
            {
                Description = "At least one health check is unhealthy.",
                Content = response.Content
            });
            return operation;
        }
    }
}
