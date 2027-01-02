using Civilization.Net;
using NUnit.Framework;

public class ServerCommandLineTests
{
    [Test]
    public void NoArgs_DoesNotRequestServer_AndUsesDefaultPort()
    {
        ServerCommandLineOptions options = ServerCommandLine.Parse(new string[0]);

        Assert.IsFalse(options.ServerRequested);
        Assert.AreEqual((ushort)7777, options.Port);
        Assert.IsFalse(options.PortSpecified);
        Assert.IsFalse(options.PortInvalid);
    }

    [Test]
    public void NullArgs_UseDefaults()
    {
        ServerCommandLineOptions options = ServerCommandLine.Parse(null);

        Assert.IsFalse(options.ServerRequested);
        Assert.AreEqual((ushort)7777, options.Port);
        Assert.IsFalse(options.PortInvalid);
    }

    [Test]
    public void ServerFlag_RequestsServer()
    {
        ServerCommandLineOptions options = ServerCommandLine.Parse(new[] { "-server" });

        Assert.IsTrue(options.ServerRequested);
        Assert.AreEqual((ushort)7777, options.Port);
    }

    [Test]
    public void ServerFlag_IsCaseInsensitive()
    {
        ServerCommandLineOptions options = ServerCommandLine.Parse(new[] { "-SERVER", "-Port", "8000" });

        Assert.IsTrue(options.ServerRequested);
        Assert.AreEqual((ushort)8000, options.Port);
        Assert.IsFalse(options.PortInvalid);
    }

    [Test]
    public void PortFlag_SetsPort()
    {
        ServerCommandLineOptions options = ServerCommandLine.Parse(new[] { "-server", "-port", "8123" });

        Assert.IsTrue(options.ServerRequested);
        Assert.AreEqual((ushort)8123, options.Port);
        Assert.IsTrue(options.PortSpecified);
        Assert.IsFalse(options.PortInvalid);
    }

    [Test]
    public void UnknownArgs_AreIgnored()
    {
        ServerCommandLineOptions options = ServerCommandLine.Parse(new[] { "-batchmode", "-logFile", "x.log", "-port", "7001" });

        Assert.IsFalse(options.ServerRequested);
        Assert.AreEqual((ushort)7001, options.Port);
        Assert.IsFalse(options.PortInvalid);
    }

    [TestCase("0")]
    [TestCase("65536")]
    [TestCase("-1")]
    [TestCase("abc")]
    [TestCase("")]
    public void InvalidPort_UsesDefaultAndReportsInvalid(string value)
    {
        ServerCommandLineOptions options = ServerCommandLine.Parse(new[] { "-server", "-port", value });

        Assert.IsTrue(options.ServerRequested);
        Assert.AreEqual((ushort)7777, options.Port);
        Assert.IsTrue(options.PortSpecified);
        Assert.IsTrue(options.PortInvalid);
        Assert.AreEqual(value, options.InvalidPortValue);
    }

    [Test]
    public void MissingPort_UsesDefaultAndReportsInvalid()
    {
        ServerCommandLineOptions options = ServerCommandLine.Parse(new[] { "-server", "-port" });

        Assert.IsTrue(options.ServerRequested);
        Assert.AreEqual((ushort)7777, options.Port);
        Assert.IsTrue(options.PortInvalid);
        Assert.AreEqual(string.Empty, options.InvalidPortValue);
    }

    [Test]
    public void PortBeforeServerFlag_MissingPortDoesNotConsumeFlag()
    {
        ServerCommandLineOptions options = ServerCommandLine.Parse(new[] { "-port", "-server" });

        Assert.IsTrue(options.ServerRequested);
        Assert.AreEqual((ushort)7777, options.Port);
        Assert.IsTrue(options.PortInvalid);
    }

    [Test]
    public void LastValidPort_Wins()
    {
        ServerCommandLineOptions options = ServerCommandLine.Parse(new[] { "-port", "8100", "-port", "8200" });

        Assert.AreEqual((ushort)8200, options.Port);
        Assert.IsFalse(options.PortInvalid);
    }
}
