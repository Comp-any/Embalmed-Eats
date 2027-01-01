using TestHarness;

namespace EmbalmedEats.Tests;

/// <summary>Tells the harness whose tests these are. Most of the tests are Lua files in assets/embalmedeatstests/config/selftest/.</summary>
public sealed class EmbalmedEatsTests : TestMod
{
    public override string Of => "embalmedeats";
}
