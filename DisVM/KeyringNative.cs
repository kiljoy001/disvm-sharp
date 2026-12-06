namespace DisVM;

/// <summary>
/// <c>$Keyring</c> (module/keyring.m).  The digest, cipher and IPint half is
/// shared with $Crypt and $IPints; certificates and the public-key half are
/// not bound yet.
/// </summary>
public static class KeyringNative
{
    public static DisNativeModule Create()
    {
        var keyring = new DisNativeModule("$Keyring");
        CryptNative.AddExports(keyring);
        IPintsNative.AddExports(keyring, keyring: true);
        return keyring;
    }
}
