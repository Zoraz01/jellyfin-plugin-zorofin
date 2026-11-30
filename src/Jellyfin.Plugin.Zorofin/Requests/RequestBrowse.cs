using System;
using System.Collections.Generic;
using System.Globalization;

namespace Jellyfin.Plugin.Zorofin.Requests;

/// <summary>
/// Browse-by-category support for Requests (capability "requestsBrowse" version 1): the studios and networks the
/// apps show as logo tiles, and the Seerr discover paths behind every browse page. Seerr has no "list all studios"
/// route, so the tiles are a fixed list of well-known TMDB companies; names and logos are refreshed from Seerr.
/// </summary>
public static class RequestBrowse
{
    /// <summary>Sorts a browse page can use.</summary>
    public static readonly IReadOnlyList<string> Sorts = new[] { "popular", "newest", "top" };

    /// <summary>Gets the movie studios shown as tiles, in display order (TMDB company id, name, logo path).</summary>
    public static IReadOnlyList<BrowseCompany> Studios { get; } = new BrowseCompany[]
    {
        new(2, "Disney", "/wdrCwmRnLFJhEoH8GSfymY85KHT.png"),
        new(3, "Pixar", "/1TjvGVDMYsj6JBxOAkUHpPEwLf7.png"),
        new(420, "Marvel Studios", "/hUzeosd33nzE5MCNsZxCGEKTXaQ.png"),
        new(1, "Lucasfilm", null),
        new(174, "Warner Bros. Pictures", "/ky0xOc5OrhzkZ1N6KyUxacfQsCk.png"),
        new(9993, "DC", "/2Tc1P3Ac8M479naPp1kYT3izLS5.png"),
        new(33, "Universal", "/8lvHyhjr8oUKOOy2dKXoALWKdp0.png"),
        new(4, "Paramount", "/fycMZt242LVjagMByZOLUGbCvv3.png"),
        new(34, "Sony Pictures", "/GagSvqWlyPdkFHMfQ3pNq6ix9P.png"),
        new(127928, "20th Century Studios", "/h0rjX5vjW5r8yEnUBStFarjcLT4.png"),
        new(521, "DreamWorks", "/kP7t6RwGz2AvvTkvnI1uteEwHet.png"),
        new(41077, "A24", "/1ZXsGaFPgrgS6ZZGS37AqD5uU12.png"),
        new(10342, "Studio Ghibli", null),
        new(1632, "Lionsgate", null),
        new(3172, "Blumhouse", null),
        new(90733, "Neon", null),
    };

    /// <summary>Gets the TV networks and streaming services shown as tiles, in display order.</summary>
    public static IReadOnlyList<BrowseCompany> Networks { get; } = new BrowseCompany[]
    {
        new(213, "Netflix", "/wwemzKWzjKYJFfCeiB57q3r4Bcm.png"),
        new(49, "HBO", "/tuomPhY2UtuPTqqFnKMVHvSb724.png"),
        new(2552, "Apple TV+", "/4KAy34EHvRM25Ih8wb82AuGU7zJ.png"),
        new(2739, "Disney+", "/gJ8VX6JSu3ciXHuC2dDGAo2lvwM.png"),
        new(1024, "Prime Video", "/ifhbNuuVnlwYy5oXA5VIb2YR8AZ.png"),
        new(453, "Hulu", "/pqUTCleNUiTLAVlelGxUgWn1ELh.png"),
        new(4330, "Paramount+", "/fi83B1oztoS47xxcemFdPMhIzK.png"),
        new(3353, "Peacock", "/gIAcGTjKKr0KOHL5s4O36roJ8p7.png"),
        new(88, "FX", null),
        new(174, "AMC", "/pmvRmATOCaDykE6JrVoeYxlFHw3.png"),
        new(67, "Showtime", "/Allse9kbjiP6ExaQrnSpIhkurEi.png"),
        new(318, "Starz", "/8GJjw3HHsAJYwIWKIPBPfqMxlEa.png"),
        new(6, "NBC", "/o3OedEP0f9mfZr33jz2BfXOUK5.png"),
        new(16, "CBS", "/nm8d7P7MJNiBLdgIzUK0gkuEA4r.png"),
        new(2, "ABC", "/ndAvF4JLsliGreX87jAc9GdjmJY.png"),
        new(19, "FOX", "/1DSpHrWyOORkL9N2QHX7Adt31mQ.png"),
        new(71, "The CW", "/ge9hzeaU7nMtQ4PjkFlc68dGAJ9.png"),
        new(4, "BBC One", "/mVn7xESaTNmjBUyUtGNvDQd3CT1.png"),
        new(56, "Cartoon Network", "/c5OC6oVCg6QP4eqzW6XIq17CQjI.png"),
        new(80, "Adult Swim", "/9AKyspxVzywuaMuZ1Bvilu8sXly.png"),
        new(13, "Nickelodeon", "/ikZXxg6GnwpzqiZbRPhJGaZapqB.png"),
        new(4353, "Discovery+", "/1D1bS3Dyw4ScYnFWTlBOvJXC3nb.png"),
    };

    /// <summary>
    /// Builds the Seerr discover path for one browse page. Every input must already be validated by the caller;
    /// this only combines them, and returns null for combinations Seerr does not support.
    /// </summary>
    /// <param name="kind">"movies" or "tv".</param>
    /// <param name="sort">"popular", "newest" or "top".</param>
    /// <param name="genre">TMDB genre id, or null.</param>
    /// <param name="studio">TMDB company id (movies only), or null.</param>
    /// <param name="network">TMDB network id (TV only), or null.</param>
    /// <param name="page">Page number.</param>
    /// <param name="today">Today's date, which "newest" uses so unreleased titles stay in Coming soon.</param>
    /// <returns>The relative Seerr path with query, or null.</returns>
    public static string? CatalogPath(string kind, string sort, int? genre, int? studio, int? network, int page, DateOnly today)
    {
        var movies = kind == "movies";
        if ((!movies && kind != "tv") || !Contains(Sorts, sort) || (movies && network is not null) || (!movies && studio is not null))
        {
            return null;
        }

        var query = new List<string> { Invariant($"page={page}") };
        var date = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        switch (sort)
        {
            case "newest":
                query.Add(movies ? "sortBy=primary_release_date.desc" : "sortBy=first_air_date.desc");
                query.Add((movies ? "primaryReleaseDateLte=" : "firstAirDateLte=") + date);
                query.Add("voteCountGte=5"); // hides placeholder entries with no audience yet
                break;
            case "top":
                query.Add("sortBy=vote_average.desc");
                query.Add(movies ? "voteCountGte=500" : "voteCountGte=200");
                break;
            default:
                query.Add("sortBy=popularity.desc");
                break;
        }

        if (genre is { } g)
        {
            query.Add(Invariant($"genre={g}"));
        }

        if (studio is { } s)
        {
            query.Add(Invariant($"studio={s}"));
        }

        if (network is { } n)
        {
            query.Add(Invariant($"network={n}"));
        }

        return "api/v1/discover/" + kind + "?" + string.Join('&', query);
    }

    private static bool Contains(IReadOnlyList<string> list, string value)
    {
        foreach (var item in list)
        {
            if (item == value)
            {
                return true;
            }
        }

        return false;
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A studio or network tile.</summary>
/// <param name="Id">TMDB id.</param>
/// <param name="Name">Display name, used when Seerr cannot be read.</param>
/// <param name="LogoPath">TMDB logo path, used when Seerr cannot be read.</param>
public sealed record BrowseCompany(int Id, string Name, string? LogoPath);
