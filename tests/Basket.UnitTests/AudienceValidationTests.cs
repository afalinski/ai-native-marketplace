using eShop.Basket.API.Extensions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace eShop.Basket.UnitTests;

[TestClass]
public class AudienceValidationTests
{
    // The shared setup turns audience validation off. Basket turns it back on.
    [TestMethod]
    public void Basket_ValidatesItsAudience()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string>
        {
            ["Identity:Url"] = "http://identity.test",
            ["Identity:Audience"] = "basket",
        });

        builder.AddApplicationServices();

        using var services = builder.Services.BuildServiceProvider();
        var parameters = services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme).TokenValidationParameters;
        Assert.IsTrue(parameters.ValidateAudience);
        Assert.AreEqual("basket", parameters.ValidAudience);
    }
}
