using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Hosting.PublicTextReading;

public static class NewsModelConfiguration
{
    public static void AddNewsModel(this IServiceCollection services, IConfiguration configuration)
    {
        if (configuration["NewsModels:Directory"] is { Length: > 0 } modelDirectory)
            services.AddSingleton<INewsModel>(new OnnxNewsModel(modelDirectory));
    }
}
