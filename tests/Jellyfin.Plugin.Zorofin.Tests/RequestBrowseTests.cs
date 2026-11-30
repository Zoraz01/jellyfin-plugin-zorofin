using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using Jellyfin.Plugin.Zorofin.Requests;
using Xunit;

namespace Jellyfin.Plugin.Zorofin.Tests;

public class RequestBrowseTests
{
    private static readonly DateOnly Today = new(2026, 11, 25);

    private sealed class FakeUpstream : UpstreamClient
    {
        public FakeUpstream()
            : base(null!)
        {
        }

        public List<(string Path, int? ActAs)> Calls { get; } = new();

        public Func<string, UpstreamResult> Respond { get; set; } = _ => new UpstreamResult(200, new JsonObject());

        public override Task<UpstreamResult> SendAsync(ServiceEndpoint endpoint, HttpMethod method, string relativePath, JsonNode? body, int? actAsSeerrUser, CancellationToken cancellationToken)
        {
            lock (Calls)
            {
                Calls.Add((relativePath, actAsSeerrUser));
            }

            return Task.FromResult(Respond(relativePath));
        }
    }

    private static ServiceEndpoint Seerr()
    {
        Assert.True(ServiceEndpoint.TryCreate("http://seerr:5055", "key", out var endpoint));
        return endpoint;
    }

    [Theory]
    [InlineData("movies", "popular", null, null, null, "api/v1/discover/movies?page=2&sortBy=popularity.desc")]
    [InlineData("movies", "newest", 28, null, null, "api/v1/discover/movies?page=2&sortBy=primary_release_date.desc&primaryReleaseDateLte=2026-11-25&voteCountGte=5&genre=28")]
    [InlineData("movies", "top", null, 420, null, "api/v1/discover/movies?page=2&sortBy=vote_average.desc&voteCountGte=500&studio=420")]
    [InlineData("tv", "newest", null, null, 213, "api/v1/discover/tv?page=2&sortBy=first_air_date.desc&firstAirDateLte=2026-11-25&voteCountGte=5&network=213")]
    [InlineData("tv", "top", 18, null, 49, "api/v1/discover/tv?page=2&sortBy=vote_average.desc&voteCountGte=200&genre=18&network=49")]
    public void CatalogPathCombinesValidatedFilters(string kind, string sort, int? genre, int? studio, int? network, string expected) =>
        Assert.Equal(expected, RequestBrowse.CatalogPath(kind, sort, genre, studio, network, 2, Today));

    [Theory]
    [InlineData("movie", "popular", null, null)]
    [InlineData("movies", "random", null, null)]
    [InlineData("movies", "popular", null, 213)]
    [InlineData("tv", "popular", 420, null)]
    public void CatalogPathRejectsUnsupportedCombinations(string kind, string sort, int? studio, int? network) =>
        Assert.Null(RequestBrowse.CatalogPath(kind, sort, null, studio, network, 1, Today));

    [Fact]
    public void TileListsHaveUniqueIdsAndSafeLogos()
    {
        foreach (var list in new[] { RequestBrowse.Studios, RequestBrowse.Networks })
        {
            Assert.Equal(list.Count, list.Select(c => c.Id).Distinct().Count());
            Assert.All(list, c => Assert.True(c.LogoPath is null || RequestShaper.IsImagePath(c.LogoPath), c.Name));
        }
    }

    [Fact]
    public void GenreTilesKeepOneSafeBackdropAndSortByName()
    {
        var tiles = RequestShaper.ShapeGenreTiles(JsonNode.Parse("""
            [{"id":35,"name":"Comedy","backdrops":["../x.jpg","/c.jpg"]},
             {"id":28,"name":"Action","backdrops":[]},
             {"id":0,"name":"Bad"},{"id":5,"name":" "}]
            """));
        Assert.Equal("""[{"id":28,"name":"Action","backdropPath":null},{"id":35,"name":"Comedy","backdropPath":"/c.jpg"}]""", tiles.ToJsonString());
    }

    [Fact]
    public void CompanyUsesSeerrDetailsOnlyForTheSameId()
    {
        var fallback = new BrowseCompany(213, "Netflix", "/n.png");
        Assert.Equal("""{"id":213,"name":"Netflix Inc","logoPath":"/new.png"}""", RequestShaper.ShapeCompany(JsonNode.Parse("""{"id":213,"name":"Netflix Inc","logoPath":"/new.png","homepage":"x"}"""), fallback).ToJsonString());
        Assert.Equal("""{"id":213,"name":"Netflix","logoPath":"/n.png"}""", RequestShaper.ShapeCompany(JsonNode.Parse("""{"id":1,"name":"Other","logoPath":"/o.png"}"""), fallback).ToJsonString());
        Assert.Equal("""{"id":213,"name":"Netflix","logoPath":"/n.png"}""", RequestShaper.ShapeCompany(null, fallback).ToJsonString());
        Assert.Equal("""{"id":213,"name":"Netflix","logoPath":"/n.png"}""", RequestShaper.ShapeCompany(JsonNode.Parse("""{"id":213,"name":"","logoPath":"http://evil/x.png"}"""), fallback).ToJsonString());
    }

    [Fact]
    public async Task BrowseIsSharedCachedAndNeverActsAsAViewer()
    {
        var upstream = new FakeUpstream
        {
            Respond = path => path switch
            {
                "api/v1/discover/genreslider/movie" => new UpstreamResult(200, JsonNode.Parse("""[{"id":28,"name":"Action","backdrops":["/a.jpg"]}]""")),
                "api/v1/discover/genreslider/tv" => new UpstreamResult(502, null),
                "api/v1/genres/tv" => new UpstreamResult(200, JsonNode.Parse("""[{"id":18,"name":"Drama"}]""")),
                _ when path.StartsWith("api/v1/network/213", StringComparison.Ordinal) => new UpstreamResult(200, JsonNode.Parse("""{"id":213,"name":"Netflix","logoPath":"/nf.png"}""")),
                _ => new UpstreamResult(0, null),
            },
        };
        var service = new RequestsService(upstream, new SeerrUserDirectory(upstream));
        var browse = await service.BrowseAsync(Seerr(), CancellationToken.None);
        Assert.Equal("""[{"id":28,"name":"Action","backdropPath":"/a.jpg"}]""", browse["movieGenres"]!.ToJsonString());
        Assert.Equal("""[{"id":18,"name":"Drama","backdropPath":null}]""", browse["tvGenres"]!.ToJsonString());
        Assert.Equal(RequestBrowse.Studios.Count, browse["studios"]!.AsArray().Count);
        Assert.Equal("""{"id":213,"name":"Netflix","logoPath":"/nf.png"}""", browse["networks"]![0]!.ToJsonString());
        Assert.All(upstream.Calls, c => Assert.Null(c.ActAs));

        var calls = upstream.Calls.Count;
        await service.BrowseAsync(Seerr(), CancellationToken.None);
        var repeated = upstream.Calls.Skip(calls).Select(c => c.Path).ToArray();
        Assert.DoesNotContain("api/v1/discover/genreslider/movie", repeated);
        Assert.DoesNotContain("api/v1/network/213", repeated);
    }
}
