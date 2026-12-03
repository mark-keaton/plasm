// Runs each answer ToHttp gives as ASP.NET runs a result, and prints its
// status and body: the host's own answers (Answers), and a success of its own
// per call (an envelope).
using System.Text;
using Plasm.CSharp;
using Shop.Web;

var services = new ServiceCollection()
    .AddLogging()
    .ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, SeamJson.Default))
    .BuildServiceProvider();

async Task<string> Answer(IResult result)
{
    var context = new DefaultHttpContext { RequestServices = services };
    using var body = new MemoryStream();
    context.Response.Body = body;
    await result.ExecuteAsync(context);
    return $"{context.Response.StatusCode} {Encoding.UTF8.GetString(body.ToArray())}";
}

var orders = new Orders(new Shop.Orders());
var ada = Guid.Parse("01900000-0000-7000-8000-000000000001");
Console.WriteLine("web found " + await Answer(await orders.OrderAsync(ada, default).ToHttp(o => Results.Json(new Envelope(o), WebJson.Default.Envelope))));
Console.WriteLine("web missing " + await Answer(await orders.OrderAsync(Guid.Empty, default).ToHttp()));
Console.WriteLine("web invalid " + await Answer(await orders.AddOrderAsync(" ", null, default).ToHttp(o => $"/orders/{o.Id}")));
Console.WriteLine("web added " + await Answer(await orders.AddOrderAsync("Edsger", null, default).ToHttp(o => $"/orders/{o.Id}")));
