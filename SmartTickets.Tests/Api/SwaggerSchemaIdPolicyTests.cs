using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using Moq;
using SmartTickets.Api.Controllers;
using SmartTickets.Api.OpenApi;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;

namespace SmartTickets.Tests.Api
{
    public sealed class SwaggerSchemaIdPolicyTests
    {
        [Fact]
        public void SwaggerDocument_UsesUniqueClrIdentityForTypesWithMatchingShortNames()
        {
            var services = new ServiceCollection();
            services.AddLogging();
            var environment = new Mock<IWebHostEnvironment>();
            environment.SetupGet(value => value.ApplicationName)
                .Returns(typeof(PredictionsController).Assembly.GetName().Name!);
            environment.SetupGet(value => value.EnvironmentName).Returns("Development");
            environment.SetupGet(value => value.ContentRootPath).Returns(AppContext.BaseDirectory);
            environment.SetupGet(value => value.WebRootPath).Returns(AppContext.BaseDirectory);
            environment.SetupGet(value => value.ContentRootFileProvider).Returns(new NullFileProvider());
            environment.SetupGet(value => value.WebRootFileProvider).Returns(new NullFileProvider());
            services.AddSingleton(environment.Object);
            services
                .AddMvcCore()
                .AddApplicationPart(typeof(PredictionsController).Assembly)
                .AddApplicationPart(typeof(SchemaCollisionController).Assembly)
                .AddApiExplorer();
            services.AddSwaggerGen(options =>
            {
                options.SwaggerDoc("v1", new OpenApiInfo { Title = "Schema ID regression", Version = "v1" });
                options.CustomSchemaIds(SwaggerSchemaIdPolicy.GetSchemaId);
            });

            using var serviceProvider = services.BuildServiceProvider();
            var document = serviceProvider
                .GetRequiredService<ISwaggerProvider>()
                .GetSwagger("v1");

            var firstSchemaId = SwaggerSchemaIdPolicy.GetSchemaId(typeof(First.CollisionResponse));
            var secondSchemaId = SwaggerSchemaIdPolicy.GetSchemaId(typeof(Second.CollisionResponse));

            Assert.NotEqual(firstSchemaId, secondSchemaId);
            Assert.Contains(firstSchemaId, document.Components.Schemas.Keys);
            Assert.Contains(secondSchemaId, document.Components.Schemas.Keys);
        }
    }

    [ApiController]
    [Route("test/openapi-schema-collision")]
    public sealed class SchemaCollisionController : ControllerBase
    {
        [HttpGet("first")]
        [ProducesResponseType(typeof(First.CollisionResponse), StatusCodes.Status200OK)]
        public ActionResult<First.CollisionResponse> GetFirst() =>
            new First.CollisionResponse { Value = "first" };

        [HttpGet("second")]
        [ProducesResponseType(typeof(Second.CollisionResponse), StatusCodes.Status200OK)]
        public ActionResult<Second.CollisionResponse> GetSecond() =>
            new Second.CollisionResponse { Value = "second" };
    }

    namespace First
    {
        public sealed class CollisionResponse
        {
            public string Value { get; init; } = string.Empty;
        }
    }

    namespace Second
    {
        public sealed class CollisionResponse
        {
            public string Value { get; init; } = string.Empty;
        }
    }
}
