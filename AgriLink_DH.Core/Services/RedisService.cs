using System.Collections.Concurrent;
using StackExchange.Redis;
using System.Text.Json;
using AgriLink_DH.Domain.Interface;

namespace AgriLink_DH.Core.Services;

public class RedisService : ICacheService
{
    private readonly IConnectionMultiplexer _redis;
    private readonly IDatabase _database;

    // Fallback in-memory cho Refresh Token khi Redis cloud tạm offline (tránh lỗi 500 khi Login/Refresh)
    private static readonly ConcurrentDictionary<string, (string Token, DateTime ExpiryUtc)> _fallbackRefreshTokens = new();

    public RedisService(IConnectionMultiplexer redis)
    {
        _redis = redis;
        _database = _redis.GetDatabase();
    }

    // ========== Refresh Token Methods ==========
    
    public async Task<bool> SetRefreshTokenAsync(string userId, string refreshToken, TimeSpan expiration)
    {
        var key = $"refresh_token:{userId}";
        _fallbackRefreshTokens[key] = (refreshToken, DateTime.UtcNow.Add(expiration));

        if (!_redis.IsConnected) return true;
        try { return await _database.StringSetAsync(key, refreshToken, expiration); }
        catch { return true; }
    }

    public async Task<string?> GetRefreshTokenAsync(string userId)
    {
        var key = $"refresh_token:{userId}";
        if (_redis.IsConnected)
        {
            try
            {
                var value = await _database.StringGetAsync(key);
                if (value.HasValue) return value.ToString();
            }
            catch { /* fallback below */ }
        }

        if (_fallbackRefreshTokens.TryGetValue(key, out var entry) && DateTime.UtcNow < entry.ExpiryUtc)
            return entry.Token;

        _fallbackRefreshTokens.TryRemove(key, out _);
        return null;
    }

    public async Task<bool> DeleteRefreshTokenAsync(string userId)
    {
        var key = $"refresh_token:{userId}";
        _fallbackRefreshTokens.TryRemove(key, out _);

        if (!_redis.IsConnected) return true;
        try { return await _database.KeyDeleteAsync(key); }
        catch { return true; }
    }

    // ========== Generic Cache Methods ==========
    
    /// <summary>
    /// Get cached object (deserialized from JSON) — fail-fast nếu Redis đang offline để không treo request 10s
    /// </summary>
    public async Task<T?> GetAsync<T>(string key) where T : class
    {
        if (!_redis.IsConnected) return null;

        var value = await _database.StringGetAsync(key);
        if (!value.HasValue)
            return null;

        return JsonSerializer.Deserialize<T>(value.ToString());
    }

    /// <summary>
    /// Set object to cache (serialized as JSON)
    /// </summary>
    public async Task<bool> SetAsync<T>(string key, T value, TimeSpan? expiration = null) where T : class
    {
        if (!_redis.IsConnected) return false;

        var json = JsonSerializer.Serialize(value);
        
        if (expiration.HasValue)
        {
            return await _database.StringSetAsync(key, json, expiration.Value);
        }
        
        return await _database.StringSetAsync(key, json);
    }

    /// <summary>
    /// Delete cache key
    /// </summary>
    public async Task<bool> DeleteAsync(string key)
    {
        if (!_redis.IsConnected) return false;
        return await _database.KeyDeleteAsync(key);
    }

    /// <summary>
    /// Check if key exists
    /// </summary>
    public async Task<bool> ExistsAsync(string key)
    {
        if (!_redis.IsConnected) return false;
        return await _database.KeyExistsAsync(key);
    }

    /// <summary>
    /// Delete keys matching a pattern (e.g. "prefix:*")
    /// Warning: Uses KEYS/SCAN, performant impact on large datasets
    /// </summary>
    public async Task DeleteByPatternAsync(string pattern)
    {
        if (!_redis.IsConnected) return;

        // Get all endpoints
        var endpoints = _redis.GetEndPoints();
        foreach (var endpoint in endpoints)
        {
            var server = _redis.GetServer(endpoint);
            if (server.IsConnected)
            {
                // Use Keys() which uses SCAN under the hood in newer StackExchange.Redis
                await foreach (var key in server.KeysAsync(pattern: pattern))
                {
                    await _database.KeyDeleteAsync(key);
                }
            }
        }
    }
}
