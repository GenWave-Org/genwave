using System.Globalization;
using GenWave.TalkRules.Tests.Fixtures;

namespace GenWave.TalkRules.Tests;

// gh-#1050: the description reads the same on every machine; fr-FR writes "15 %" for P0.
public sealed class SelfNameRuleDescriptionTests
{
    [Fact]
    public void ThePercentIsWrittenTheSameUnderAnyCulture()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var rule = new SelfNameRule(new CountingSelfNameRoll(lands: true), new RosterPersonaStore("Flip"), new ThrowingCardSource());

            Assert.StartsWith("On about 15% of breaks,", rule.Describe().WhatItDoes);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
