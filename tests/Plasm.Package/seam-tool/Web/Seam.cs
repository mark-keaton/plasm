// What the seam is told: the F# type whose members this host calls, and the
// class that answers HTTP.
using Plasm.CSharp;

[assembly: SeamData(typeof(Shop.Orders))]
[assembly: SeamHttp(typeof(Shop.Web.Answers))]
