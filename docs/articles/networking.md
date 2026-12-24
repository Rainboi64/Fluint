# Networking

Fluint has one contract for carrying messages between two programs: `Fluint.Layer.Networking.INetworkTransport`. It knows nothing about what is in the messages. Its only user so far is [building a level together](multiplayer.md).

```csharp
using var listener = transport.Listen(0);               // Any free port; listener.Address is what the other side needs.
using var connection = await listener.AcceptAsync(cancellation);
var message = await connection.ReceiveAsync(longest: 1024, cancellation);   // Null: the other side has ended it.
await connection.SendAsync(answer, cancellation);
```

The module `Fluint.Networking.Loopback` implements it with TCP on 127.0.0.1. It reaches this computer and nothing else.

## Choosing one

Transports are a list, and nobody picks one silently. With the usual rule for two modules that do the same (the first by name wins), loading one more module could open a port to the world. `Fluint.Multiplayer` works with exactly one, and otherwise says why it does not:

| Loaded | `share-host` and `share-join` say |
|---|---|
| none | `No network module is loaded, so no level can be shared.` |
| several | `Several network modules are loaded, and it is not clear which one to use:` and their names. Start with `--disable-module <name>` for all but one |

## Replacing one while it is used

Whoever keeps a connection open implements `IModuleUser`. It is asked before a module leaves, says goodbye, closes everything, and looks the transport up again the next time.

## Before one may leave this computer

What comes with Fluint is not encrypted and trusts whoever answers. A transport that reaches further must bring:

1. **Encryption.** Everything is readable now, a join code included.
2. **Knowing the host**, before anything secret is sent to it: a fingerprint of the host's key in the address, for example.
3. **Limits for strangers**, per address and before any memory is spent on them, and a relay that does not make traffic larger.
