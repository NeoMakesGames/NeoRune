using NeoRune.Cli;
using Xunit;

namespace NeoRune.Tests;

public class NetProtocolTests
{
    [Fact]
    public void PayloadsAndReplayIdsSurviveTheSdkProtocol()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var dir = Path.Combine(Path.GetTempPath(), "neorune-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "ProtocolTests.cs");
        File.WriteAllText(file, """
            using System;
            using System.Collections.Generic;
            using System.Reflection;
            using NeoRune;
            using NeoCat.Runtime;
            [ModTests]
            public class ProtocolTests
            {
                static object Call(string name, params object[] args) => typeof(NeoCatSession).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, args)!;
                public void LiteralBackslashesAndEmptyValues()
                {
                    foreach (var value in new[] { "", "\\n", "\\t", "a\nb\tc\\d", "こんにちは 😀" })
                        ModAssert.Equal(value, Call("Unescape", Call("Escape", value)));
                }
                public void HelperJsonKeepsUnicodeAndControls()
                {
                    ModAssert.Equal("こんにちは 😀\r\n\t\\n", Call("Json", "{\"message\":\"こんにちは 😀\\r\\n\\t\\\\n\"}", "message"));
                }
                public void ReplayedRecordDoesNotRaiseAnotherEvent()
                {
                    var session = new NeoCatSession();
                    var records = (List<string>)typeof(NeoCatSession).GetField("receivedRecords", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(session)!;
                    records.Add("Bob\nepoch-1");
                    typeof(NeoCatSession).GetMethod("Handle", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(session, new object[] { "Bob", "X\tepoch-1\tM\twave\t" });
                    ModAssert.Equal(0, session.Peers.Count);
                    ModAssert.Equal(1, records.Count);
                }
                public void LocalLibraryApiKeepsModScopeAndEscapedFields()
                {
                    var frame = NeoCatWire.Frame("ExampleMod", "share", "Alice", "one\ntwo", "literal\\n and こんにちは");
                    var parts = frame.Split('\n');
                    ModAssert.Equal(6, parts.Length);
                    ModAssert.Equal("1", parts[0]);
                    ModAssert.Equal("ExampleMod", NeoCatWire.Decode(parts[1]));
                    ModAssert.Equal("one\ntwo", NeoCatWire.Decode(parts[4]));
                    ModAssert.Equal("literal\\n and こんにちは", NeoCatWire.Decode(parts[5]));
                }
                public void DisconnectedBrowserQueuesWithoutAnyRelayFallback()
                {
                    var session = new NeoCatSession { ModName = "Demo", NeoCatAvailable = true, Me = "Alice", UseTailcat = true, Relay = "https://example.invalid/forbidden" };
                    var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    foreach (var field in typeof(NeoCatSession).GetFields(flags))
                        if (field.FieldType == typeof(string)) field.SetValue(session, "");
                    var browser = new NeoCatBrowserHost();
                    typeof(NeoCatSession).GetField("http", flags)!.SetValue(session, browser);
                    typeof(NeoCatSession).GetField("roomRequest", flags)!.SetValue(session, -2);
                    typeof(NeoCatSession).GetMethod("TailcatPump", flags)!.Invoke(session, new object[] { 10.0 });
                    ModAssert.True(session.NeoCatAvailable);
                    ModAssert.False(session.BrowserTransportAvailable);
                    ModAssert.False(session.TailcatReady);
                    ModAssert.False(session.CanExchange());
                    ModAssert.Equal("data/Demo", typeof(NeoCatSession).GetMethod("TransportUrl", flags)!.Invoke(session, null)!);
                    session.Send("wave", "");
                    var queue = (List<string>)typeof(NeoCatSession).GetField("outbox", flags)!.GetValue(session)!;
                    ModAssert.Equal(1, queue.Count, "disconnected message stays queued");
                    browser.Ready = true; session.BrowserTransportAvailable = true; session.TailcatReady = true;
                    ModAssert.True(session.CanExchange());
                    browser.Ready = false;
                    ModAssert.False(session.CanExchange(), "browser loss blocks sends immediately");
                }
                public void BootstrapAcceptsOnlyConnectionDetailsForThisRoster()
                {
                    var session = new NeoCatSession { ModName = "Demo", Me = "Alice", Players = new List<string> { "Bob" } };
                    var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    var host = (string)typeof(NeoCatSession).GetMethod("BootstrapHost", flags)!.Invoke(session, null)!;
                    if (host == session.Me) { session.Me = "Bob"; session.Players = new List<string> { "Alice" }; }
                    var topic = (string)typeof(NeoCatSession).GetMethod("BootstrapTopic", flags)!.Invoke(session, null)!;
                    var offer = "tc" + new string('a', 40) + "|1|" + new string('b', 48);
                    var accept = typeof(NeoCatSession).GetMethod("AcceptBootstrap", flags)!;
                    bool Accept(string t, string payload) => (bool)accept.Invoke(session, new object[] { t, payload })!;
                    ModAssert.True(Accept(topic, "NCBOOT1\tDemo\t" + host + "\t" + offer));
                    ModAssert.False(Accept(topic + "other", "NCBOOT1\tDemo\t" + host + "\t" + offer));
                    ModAssert.False(Accept(topic, "NCBOOT1\tOtherMod\t" + host + "\t" + offer));
                    ModAssert.False(Accept(topic, "M\twave\tgameplay must never enter via bootstrap"));
                    ModAssert.False(Accept(topic, "NCBOOT1\tDemo\t" + host + "\thttps://example.invalid"));
                    ModAssert.False(Accept(topic, "NCBOOT1\tDemo\t" + host + "\t" + offer + "\textra"));
                    ModAssert.Equal(0, session.Peers.Count);
                }
                public void BootstrapStopsAfterDerpConnects()
                {
                    var session = new NeoCatSession { ModName = "Demo", Me = "Alice", TailcatReady = true, BrowserTransportAvailable = true, Players = new List<string> { "Bob" } };
                    var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    typeof(NeoCatSession).GetField("bootstrapRequest", flags)!.SetValue(session, 123);
                    typeof(NeoCatSession).GetMethod("BootstrapPump", flags)!.Invoke(session, new object[] { 100.0 });
                    ModAssert.Equal(123, typeof(NeoCatSession).GetField("bootstrapRequest", flags)!.GetValue(session)!);
                    typeof(NeoCatSession).GetField("ownOffer", flags)!.SetValue(session, "descriptor");
                    var payload = (string)typeof(NeoCatSession).GetMethod("BootstrapPayload", flags)!.Invoke(session, null)!;
                    ModAssert.Equal("NCBOOT1\tDemo\tAlice\tdescriptor", payload);
                }
                public void Utf8BudgetBoundsNativeBatchesConservatively()
                {
                    var budget = typeof(NeoCatSession).GetMethod("Utf8Budget", BindingFlags.NonPublic | BindingFlags.Static)!;
                    foreach (var text in new[] { "ASCII", "こんにちは 😀", "a\nb\tc" })
                        ModAssert.True((int)budget.Invoke(null, new object[] { text })! >= System.Text.Encoding.UTF8.GetByteCount(text));
                }
                public void BrowserTitlePreservesWhitespaceSeparatorsAndUnicode()
                {
                    var decode = typeof(NeoCatBrowserHost).GetMethod("Decode", BindingFlags.NonPublic | BindingFlags.Static)!;
                    ModAssert.Equal("a  b|c\t\n\\こんにちは 😀", decode.Invoke(null, new object[] { "a\\s\\sb\\pc\\t\\n\\\\こんにちは 😀" })!);
                }
            }
            """);
        var results = TestCommand.RunTests(Directory.GetFiles(Path.Combine(root, "sdk", "NeoRune.Sdk", "src"), "*.cs")
            .Concat(Directory.GetFiles(Path.Combine(root, "src", "NeoCat.Runtime"), "*.cs")).Append(file).ToList(),
            Path.Combine(root, "artifacts", "sdk", "ref"), out var errors);
        Assert.Empty(errors);
        Assert.Equal(9, results.Count);
        Assert.All(results, result => Assert.True(result.Passed, result.Name + ": " + result.Message));
    }
}
