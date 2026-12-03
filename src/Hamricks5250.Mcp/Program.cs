// Ham5250-Claude.exe: the connector Claude Desktop starts. It speaks MCP over stdin/stdout and passes each
// request to the running Ham 5250 app over a pipe that only this Windows user can open.
// Nothing here talks to the network, and nothing but protocol messages is ever written to stdout.
using System.Text;
using Hamricks5250.Core.Remote;

var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.2.0";
var utf8 = new UTF8Encoding(false);
using var stdin = new StreamReader(Console.OpenStandardInput(), utf8);
using var stdout = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true, NewLine = "\n" };

var client = new RemotePipeClient();
var server = new McpStdioServer(stdin, stdout, client.CallAsync, version);
await server.RunAsync(CancellationToken.None);
