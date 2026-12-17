// <copyright file="PriceSession.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

#nullable enable

namespace GameHelper.Prices
{
    using System;
    using System.Collections.Concurrent;
    using System.Net.Http;
    using System.Threading;
    using System.Threading.Tasks;
    using GameHelper.Utils;

    /// <summary>One refresh round. A URL wanted by several price lists is downloaded once.</summary>
    internal sealed class PriceSession
    {
        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
        private static readonly HttpClient Http = CreateHttpClient();

        private readonly ConcurrentDictionary<string, Lazy<Task<string?>>> responses = new(StringComparer.Ordinal);

        public int RequestCount => this.responses.Count;

        /// <summary>Returns the JSON body, or null when the request failed.</summary>
        public Task<string?> GetAsync(string url) =>
            this.responses.GetOrAdd(url, u => new Lazy<Task<string?>>(() => DownloadAsync(u))).Value;

        public bool IsRateLimited(string url) => IsNinja(url) && DateTimeOffset.UtcNow < PoeNinjaRequests.RetryAt;

        private static bool IsNinja(string url) => new Uri(url).Host == "poe.ninja";

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("GameHelper");
            return client;
        }

        private static async Task<string?> DownloadAsync(string url)
        {
            try
            {
                using var timeout = new CancellationTokenSource(RequestTimeout);
                using var response = IsNinja(url)
                    ? await PoeNinjaRequests.GetAsync(Http, url, timeout.Token).ConfigureAwait(false)
                    : await Http.GetAsync(url, timeout.Token).ConfigureAwait(false);
                if (response is not { IsSuccessStatusCode: true }) return null;

                var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                return body.AsSpan().TrimStart() is [('{' or '[' or '"'), ..] ? body : null;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.IO.IOException)
            {
                return null;
            }
        }
    }
}
