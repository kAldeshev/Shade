namespace Shade
{
    /// <summary>
    /// Public keys an update installer must be signed with (installer\signing.ps1 -New writes this file).
    /// The private key stays on the release machine. To rotate keys, add the new one here first and
    /// release with the old one, so installed copies learn the new key before it is needed.
    /// </summary>
    static class UpdateKey
    {
        public static readonly string[] Keys =
        {
            "<RSAKeyValue><Modulus>7s8UxqCSW3Q4SwoukmdZ3uxqCUGBurm7SXTkTZhoLCse5qekJlKAOZLq+uHau9umcH87Wf8iZ5wobC6sHEWMg8ZKg8MOsgEWSNZLtnWUqOxz8CZU6ZriF+KPhSG1j2n1CqZcEy+ivaltYqZdB6BYtdom68uo3BXqWed6NcrGl9z6/hUNADQmQCbY1m/JJzqaDLt7bF3qx46nNESCd1yJNJgj3Ek522+JkoOPIthbaUqg9sRaD6dY+VABBKxJGDep94ttFlwP1E63QV8ru1sLaFxUBMnMpQe6xX6LaRmLuzumrEDhVwNJogrx4t6eX+w58sBintuL1tzCRKChfVzwPgw8tSOMNWszjs8Y4epRXWKs6WvO5knwPEQrf8RwMBSA5CcWehlvf6LxPPcrh+HPgUt2xh72aOPVSlUHhlIwRKGrkbreb5C+wPl9vg/gTtM1DSyF9VmzbY8WmI81VPw0+ME5f2aYwq+wN5Uo2yANZRlwBwSfF4EOm4O5wVsz44TV</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>",
        };
    }
}