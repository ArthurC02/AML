using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Aml.Contracts.Json;
using Aml.Infra.Platform;
using Aml.Services.Host;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.OpenApi;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Aml.Hosting.Host;

public sealed record ServiceHost(string Name, ProblemCodeTexts CodeTexts, bool KnowsRequestsById);

public static class HostSetup
{
    private const int BytesPerMegabyte = 1024 * 1024;

    public const int MaxFileBytes = Aml.Contracts.PublicTextReading.ReadTextItem.MaxTextLength;

    public const long DefaultMaxRequestBytes = 100L * BytesPerMegabyte;

    public static string AppVersion { get; } =
        Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

    public static void AddHostDefaults(this WebApplicationBuilder builder, ServiceHost host)
    {
        builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = builder.Configuration.GetValue<long?>("Api:MaxRequestBytes") ?? DefaultMaxRequestBytes);
        RequestLineLogging.Silence(builder.Logging);
        builder.Services.AddOpenApi(o => o.AddSchemaTransformer(DescribeSchema).AddDocumentTransformer((document, _, _) =>
        {
            NullableItems.Apply(document);
            if (host.KnowsRequestsById) DeclareRequestId(document);
            return Task.CompletedTask;
        }).CreateSchemaReferenceId = t => AmlJson.WritesAsString(t.Type) ? null : OpenApiOptions.CreateDefaultSchemaReferenceId(t));
        builder.Services.AddCodedProblemDetails(host);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            foreach (var c in AmlJson.Options.Converters) o.SerializerOptions.Converters.Add(c);
            o.SerializerOptions.TypeInfoResolver = o.SerializerOptions.TypeInfoResolver?.WithAddedModifier(AmlJson.CoreMembers);
            o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        });
        AddTelemetry(builder, host);
    }

    private const string RequestIdParameter = "RequestId";

    private static void DeclareRequestId(OpenApiDocument document)
    {
        document.Components ??= new OpenApiComponents();
        document.Components.Parameters ??= new Dictionary<string, IOpenApiParameter>();
        document.Components.Parameters[RequestIdParameter] = new OpenApiParameter
        {
            Name = PlatformRequestIds.Header,
            In = ParameterLocation.Header,
            Description = "The caller's id of this request: 32 lowercase hexadecimal characters, random. Recorded with what the platform did; "
                + "any other value is recorded as absent and does not refuse the request.",
            Schema = new OpenApiSchema { Type = JsonSchemaType.String, Pattern = "^[0-9a-f]{32}$" },
        };
        foreach (var operation in document.Paths.Values.SelectMany(p => p.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>()))
            (operation.Parameters ??= []).Add(new OpenApiParameterReference(RequestIdParameter, document));
    }

    private static Task DescribeSchema(OpenApiSchema schema, OpenApiSchemaTransformerContext ctx, CancellationToken ct)
    {
        if (AmlJson.WritesAsString(ctx.JsonTypeInfo.Type)) AsString(schema, ctx);
        if (AmlJson.ListsAsStrings(ctx.JsonTypeInfo.Type)) schema.Items ??= new OpenApiSchema { Type = JsonSchemaType.String };
        foreach (var property in ctx.JsonTypeInfo.Properties.Where(p => p.IsGetNullable && !p.IsRequired && p.AttributeProvider?.IsDefined(typeof(RequiredAttribute), true) != true)) schema.Required?.Remove(property.Name);
        foreach (var property in ctx.JsonTypeInfo.Properties) NullableItems.Mark(schema, property);
        foreach (var property in ctx.JsonTypeInfo.Properties) DeclareValues(schema, property);
        if (ctx.JsonTypeInfo.Type.IsEnum) schema.Default = null;
        return Task.CompletedTask;
    }

    private static void DeclareValues(OpenApiSchema schema, JsonPropertyInfo property)
    {
        if ((property.AttributeProvider as MemberInfo)?.GetCustomAttribute<AllowedValuesAttribute>() is not { } allowed
            || schema.Properties is null || !schema.Properties.TryGetValue(property.Name, out var declared) || declared is not OpenApiSchema value)
            return;
        (value.Items as OpenApiSchema ?? value).Enum = [.. allowed.Values.Select(v => (JsonNode)JsonValue.Create((string)v!))];
    }

    private static void AddTelemetry(WebApplicationBuilder builder, ServiceHost host)
    {
        var otel = builder.Services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(host.Name))
            .WithTracing(t => t.AddAspNetCoreInstrumentation(o => o.EnrichWithHttpRequest = (activity, request) =>
            {
                activity.SetTag("url.query", null);
                if (!host.KnowsRequestsById) return;
                activity.SetTag("url.path", null);
                activity.SetTag(PlatformRequestIds.Tag, RequestLineLogging.RequestId(request));
                activity.SetTag(RequestLineLogging.CallerTag, request.Caller());
            }).AddSource(AmlTelemetry.Name))
            .WithMetrics(m => m.AddAspNetCoreInstrumentation().AddMeter(AmlTelemetry.Name))
            .WithLogging();
        if (!string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"])) otel.UseOtlpExporter();
    }

    private static void AsString(OpenApiSchema schema, OpenApiSchemaTransformerContext ctx)
    {
        schema.Type = ctx.JsonPropertyInfo?.IsGetNullable ?? Nullable.GetUnderlyingType(ctx.JsonTypeInfo.Type) is not null ? JsonSchemaType.String | JsonSchemaType.Null : JsonSchemaType.String;
        schema.Description ??= (ctx.JsonPropertyInfo?.AttributeProvider as MemberInfo)?.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()?.Description;
    }

    public static void UseProblemAnswers(this WebApplication app)
    {
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            StatusCodeSelector = e => e is BadHttpRequestException b ? b.StatusCode : StatusCodes.Status500InternalServerError,
            SuppressDiagnosticsCallback = c => c.Exception is BadHttpRequestException || c.ExceptionHandledBy == ExceptionHandledType.ExceptionHandlerService,
        });
        app.UseStatusCodePages();
    }
}

internal static class NullableItems
{
    private const string Key = "aml-nullable-items";

    public static void Mark(OpenApiSchema schema, JsonPropertyInfo property)
    {
        if (property.AttributeProvider is not PropertyInfo info
            || new NullabilityInfoContext().Create(info) is not { GenericTypeArguments: [{ ReadState: NullabilityState.Nullable }] }
            || schema.Properties is null || !schema.Properties.TryGetValue(property.Name, out var value)
            || value is not OpenApiSchema { Items: { } items } list)
            return;
        if (items is OpenApiSchema { Type: { } type } scalar && type != JsonSchemaType.Object) scalar.Type = type | JsonSchemaType.Null;
        else (list.Metadata ??= new Dictionary<string, object>())[Key] = true;
    }

    public static void Apply(OpenApiDocument document)
    {
        foreach (var schema in document.Components?.Schemas?.Values ?? []) Wrap(schema);
    }

    private static void Wrap(IOpenApiSchema? schema)
    {
        if (schema is not OpenApiSchema s) return;
        if (s.Metadata?.Remove(Key) == true && s.Items is { } items)
            s.Items = new OpenApiSchema { OneOf = [new OpenApiSchema { Type = JsonSchemaType.Null }, items] };
        else Wrap(s.Items);
        foreach (var property in s.Properties?.Values ?? []) Wrap(property);
        foreach (var each in (s.OneOf ?? []).Concat(s.AnyOf ?? []).Concat(s.AllOf ?? [])) Wrap(each);
    }
}
