using System.Collections.Concurrent;
using OrderService.Domain.Interfaces;
using OrderService.Domain.Models;

namespace OrderService.DataAccess.Repositories;

public sealed class InMemoryIdempotencyStore : IIdempotencyStore
{
    private readonly ConcurrentDictionary<string, IdempotencyRecord> _records = new(StringComparer.Ordinal);

    public IdempotencyRecord? Get(string key) => _records.GetValueOrDefault(key);

    public bool TryAdd(string key, IdempotencyRecord record) => _records.TryAdd(key, record);
}
