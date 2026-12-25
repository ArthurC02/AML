using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json.Nodes;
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

public static class HostSetup
{
    private const int BytesPerMegabyte = 1024 * 1024;

    /// <summary>The longest text readText reads (a decoded file never has more characters than bytes).</summary>
    public const int MaxFileBytes = Aml.Contracts.PublicTextReading.ReadTextItem.MaxTextLength;

    /// <summary>Above Kestrel's 30 MB default: a batch carries many files as JSON text (CJK escapes to 6 bytes a character).</summary>
    public const long DefaultMaxRequestBytes = 100L * BytesPerMegabyte;

    /// <summary>Read here only, so the domain code does not ask which assembly it ships in.</summary>
    public static string AppVersion { get; } =
        Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

    /// <param name="codeTexts">The names and descriptions of the codes the host's problems carry.</param>
    /// <param name="echoRequestPath">False on the platform, whose callers' URLs are not its data.</param>
    /// <param name="recordRequestId">True on the platform: its operations take the bank's request id (platform-contract.md#request-id).</param>
    public static void AddHostDefaults(this WebApplicationBuilder builder, string serviceName, ProblemCodeTexts codeTexts, bool echoRequestPath = true,
        bool recordRequestId = false)
    {
        builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = builder.Configuration.GetValue<long?>("Api:MaxRequestBytes") ?? DefaultMaxRequestBytes);
        // No operation takes personal data in a URL, but a caller may still send it there.
        RequestLineLogging.Silence(builder.Logging);
        builder.Services.AddOpenApi(o => o.AddSchemaTransformer(DescribeSchema).AddDocumentTransformer((document, _, _) =>
        {
            NullableItems.Apply(document);
            if (recordRequestId) DeclareRequestId(document);
            return Task.CompletedTask;
        }).CreateSchemaReferenceId = t => AmlJson.WritesAsString(t.Type) ? null : OpenApiOptions.CreateDefaultSchemaReferenceId(t));
        builder.Services.AddCodedProblemDetails(codeTexts, echoRequestPath);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            foreach (var c in AmlJson.Options.Converters) o.SerializerOptions.Converters.Add(c);
            o.SerializerOptions.TypeInfoResolver = o.SerializerOptions.TypeInfoResolver?.WithAddedModifier(AmlJson.CoreMembers);
        });
        AddTelemetry(builder, serviceName, echoRequestPath, recordRequestId);
    }

    private const string RequestIdParameter = "RequestId";

    // One component, referenced by every operation.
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

    // A null field is left out of the JSON (AmlJson), so it is never required unless [JsonRequired].
    private static Task DescribeSchema(OpenApiSchema schema, OpenApiSchemaTransformerContext ctx, CancellationToken ct)
    {
        if (AmlJson.WritesAsString(ctx.JsonTypeInfo.Type)) AsString(schema, ctx);
        if (AmlJson.ListsAsStrings(ctx.JsonTypeInfo.Type)) schema.Items ??= new OpenApiSchema { Type = JsonSchemaType.String };
        foreach (var property in ctx.JsonTypeInfo.Properties.Where(p => p.IsGetNullable && !p.IsRequired)) schema.Required?.Remove(property.Name);
        foreach (var property in ctx.JsonTypeInfo.Properties) NullableItems.Mark(schema, property);
        foreach (var property in ctx.JsonTypeInfo.Properties) DeclareValues(schema, property);
        // An enum component is shared: a parameter default of whichever record reached it first is not the enum's default.
        if (ctx.JsonTypeInfo.Type.IsEnum) schema.Default = null;
        return Task.CompletedTask;
    }

    // A field kept as text, so that its operation refuses another value by the parameter's name; of a list, its items' values.
    private static void DeclareValues(OpenApiSchema schema, JsonPropertyInfo property)
    {
        if ((property.AttributeProvider as MemberInfo)?.GetCustomAttribute<AllowedValuesAttribute>() is not { } allowed
            || schema.Properties is null || !schema.Properties.TryGetValue(property.Name, out var declared) || declared is not OpenApiSchema value)
            return;
        (value.Items as OpenApiSchema ?? value).Enum = [.. allowed.Values.Select(v => (JsonNode)JsonValue.Create((string)v!))];
    }

    private static void AddTelemetry(WebApplicationBuilder builder, string serviceName, bool echoRequestPath, bool recordRequestId)
    {
        var otel = builder.Services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(serviceName))
            // No HttpClient instrumentation: a call to the platform carries no trace context (PlatformCall).
            .WithTracing(t => t.AddAspNetCoreInstrumentation(o => o.EnrichWithHttpRequest = (activity, request) =>
            {
                activity.SetTag("url.query", null);
                if (!echoRequestPath) activity.SetTag("url.path", null);
                if (recordRequestId) activity.SetTag(PlatformRequestIds.Tag, RequestLineLogging.RequestId(request));
            }).AddSource(AmlTelemetry.Name))
            .WithMetrics(m => m.AddAspNetCoreInstrumentation().AddMeter(AmlTelemetry.Name))
            .WithLogging();
        if (!string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"])) otel.UseOtlpExporter();
    }

    /// <summary>An id written as its text (AmlJson.Ids) is that string where it stands: the framework, seeing a converter, gives
    /// it no type, and drops the property's description when it is nullable.</summary>
    private static void AsString(OpenApiSchema schema, OpenApiSchemaTransformerContext ctx)
    {
        schema.Type = ctx.JsonPropertyInfo?.IsGetNullable ?? Nullable.GetUnderlyingType(ctx.JsonTypeInfo.Type) is not null ? JsonSchemaType.String | JsonSchemaType.Null : JsonSchemaType.String;
        schema.Description ??= (ctx.JsonPropertyInfo?.AttributeProvider as MemberInfo)?.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()?.Description;
    }

    /// <summary>A <see cref="BadHttpRequestException"/> is the client's, not a server error: its own status, no log entry.</summary>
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

/// <summary>A list whose entries can be null says so, as the framework does not. An object's items are wrapped only once the
/// components are built: earlier would put its schema there before its own transformer ran.</summary>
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
