Release signing keys the launcher trusts for its self-update, besides the built-in one (SelfUpdate.ReleasePublicKey).

To move releases to a new key:
1. Make the key pair on the signing PC (the private key never leaves it and never goes into this repository).
2. Put the PUBLIC key here as one .xml file in .NET's RSA XML form, for example release-2026-11.xml:
     <RSAKeyValue><Modulus>...</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>
   In PowerShell: $rsa.ToXmlString($false) gives exactly that (the $false means public part only).
3. Build and ship the launcher. From then on a release signed with either key installs.

A file that holds a private part (<D>, <P>, ...) stops the build with an error, and the launcher would skip it anyway.
