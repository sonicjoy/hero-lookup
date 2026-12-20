using Heroes.Core.Mapping;
using Heroes.Core.Model;

namespace Heroes.Core.Tests;

public static class TestHeroes
{
    public static Hero Make(int id, string name, string? fullName = null, long fetchedAtMs = 1_766_000_000_000, Powerstats? stats = null, string? publisher = "Marvel Comics", string? alignment = "good") =>
        new(id, name, HeroMapper.NormaliseName(name), fullName, HeroMapper.FullNameKey(fullName), publisher, alignment,
            "Male", "Human", 180, 80, "Blue", "Black", stats ?? new Powerstats(50, 50, 50, 50, 50, 50), "{}", fetchedAtMs);
}
