//
// MacKeychain.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Fluint.Layer.Levels;

namespace Fluint.Secrets;

/// <summary>The login keychain of macOS, through its Security framework.</summary>
/// <remarks>
///     Not through the <c>security</c> program: it takes the password as an argument, which every other program can read. The
///     entries are in Keychain Access under the name of the service.
/// </remarks>
/// <param name="service">Under which name everything is kept.</param>
internal sealed class MacKeychain(string service) : IKeyStore
{
    private const string Foundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string Security = "/System/Library/Frameworks/Security.framework/Security";
    private const int NotFound = -25300, Utf8 = 0x08000100;

    public bool Has(string name)
    {
        // Without its data, so the system has no reason to ask the person.
        using var query = Entry(name);
        return Copy(query, out _) switch
        {
            0 => true,
            NotFound => false,
            var status => throw Failure("looked up", status)
        };
    }

    public string? Read(string name)
    {
        using var query = Entry(name);
        query.Add("kSecReturnData", Constant(Foundation, "kCFBooleanTrue"));
        var status = Copy(query, out var data, true);
        if (status == NotFound)
        {
            return null;
        }

        if (status != 0)
        {
            throw Failure("read", status);
        }

        try
        {
            var bytes = new byte[CFDataGetLength(data)];
            Marshal.Copy(CFDataGetBytePtr(data), bytes, 0, bytes.Length);
            return Encoding.UTF8.GetString(bytes);
        }
        finally
        {
            CFRelease(data);
        }
    }

    public void Write(string name, string value)
    {
        using var query = Entry(name);
        using var change = new Query();
        change.AddData("kSecValueData", value);
        var status = SecItemUpdate(query.Handle, change.Handle);
        if (status == NotFound)
        {
            query.AddData("kSecValueData", value);
            status = SecItemAdd(query.Handle, IntPtr.Zero);
        }

        if (status != 0)
        {
            throw Failure("kept", status);
        }
    }

    public void Remove(string name)
    {
        using var query = Entry(name);
        if (SecItemDelete(query.Handle) is var status and not (0 or NotFound))
        {
            throw Failure("removed", status);
        }
    }

    private Query Entry(string name)
    {
        var query = new Query();
        query.Add("kSecClass", Constant(Security, "kSecClassGenericPassword"));
        query.AddText("kSecAttrService", service);
        query.AddText("kSecAttrAccount", name);
        return query;
    }

    private static int Copy(Query query, out IntPtr result, bool withResult = false)
    {
        result = IntPtr.Zero;
        return withResult ? SecItemCopyMatching(query.Handle, out result) : SecItemCopyMatching(query.Handle, IntPtr.Zero);
    }

    private static LevelEditException Failure(string what, int status)
    {
        var text = SecCopyErrorMessageString(status, IntPtr.Zero);
        var reason = "";
        if (text != IntPtr.Zero)
        {
            var buffer = new byte[1024];
            reason = CFStringGetCString(text, buffer, buffer.Length, Utf8) ? Encoding.UTF8.GetString(buffer.TakeWhile(part => part != 0).ToArray()) : "";
            CFRelease(text);
        }

        return new LevelEditException("keychain", $"The key could not be {what}. The keychain of this Mac says: {reason} ({status})");
    }

    private static IntPtr Constant(string library, string name)
    {
        return Marshal.ReadIntPtr(NativeLibrary.GetExport(NativeLibrary.Load(library), name));
    }

    [DllImport(Foundation)]
    private static extern IntPtr CFDictionaryCreateMutable(IntPtr allocator, nint capacity, IntPtr keyCallbacks, IntPtr valueCallbacks);

    [DllImport(Foundation)]
    private static extern void CFDictionarySetValue(IntPtr dictionary, IntPtr key, IntPtr value);

    [DllImport(Foundation)]
    private static extern IntPtr CFStringCreateWithBytes(IntPtr allocator, byte[] bytes, nint length, int encoding, byte isExternal);

    [DllImport(Foundation)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool CFStringGetCString(IntPtr text, byte[] buffer, nint size, int encoding);

    [DllImport(Foundation)]
    private static extern IntPtr CFDataCreate(IntPtr allocator, byte[] bytes, nint length);

    [DllImport(Foundation)]
    private static extern nint CFDataGetLength(IntPtr data);

    [DllImport(Foundation)]
    private static extern IntPtr CFDataGetBytePtr(IntPtr data);

    [DllImport(Foundation)]
    private static extern void CFRelease(IntPtr handle);

    [DllImport(Security)]
    private static extern int SecItemCopyMatching(IntPtr query, out IntPtr result);

    [DllImport(Security)]
    private static extern int SecItemCopyMatching(IntPtr query, IntPtr noResult);

    [DllImport(Security)]
    private static extern int SecItemAdd(IntPtr attributes, IntPtr noResult);

    [DllImport(Security)]
    private static extern int SecItemUpdate(IntPtr query, IntPtr attributes);

    [DllImport(Security)]
    private static extern int SecItemDelete(IntPtr query);

    [DllImport(Security)]
    private static extern IntPtr SecCopyErrorMessageString(int status, IntPtr reserved);

    /// <summary>A CFDictionary, which is what every call takes.</summary>
    private sealed class Query : IDisposable
    {
        private readonly List<IntPtr> _owned = [];

        public Query()
        {
            var library = NativeLibrary.Load(Foundation);
            Handle = CFDictionaryCreateMutable(IntPtr.Zero, 0, NativeLibrary.GetExport(library, "kCFTypeDictionaryKeyCallBacks"),
                NativeLibrary.GetExport(library, "kCFTypeDictionaryValueCallBacks"));
            _owned.Add(Handle);
        }

        public IntPtr Handle
        {
            get;
        }

        public void Add(string key, IntPtr value)
        {
            CFDictionarySetValue(Handle, Constant(Security, key), value);
        }

        public void AddText(string key, string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            Own(key, CFStringCreateWithBytes(IntPtr.Zero, bytes, bytes.Length, Utf8, 0));
        }

        public void AddData(string key, string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            Own(key, CFDataCreate(IntPtr.Zero, bytes, bytes.Length));
        }

        public void Dispose()
        {
            _owned.ForEach(CFRelease);
        }

        private void Own(string key, IntPtr value)
        {
            _owned.Add(value);
            Add(key, value);
        }
    }
}
