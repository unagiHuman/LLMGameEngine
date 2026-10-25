/* Engine-owned ABI wrapper. The included musl file is vendored without changes.
 * Only its standard SHA256 primitives are called; its password-crypt API is unused.
 * C# owns and pins the input, supplies 32 output bytes and retains no native pointer.
 */
#define __crypt_sha256 engine_unused_musl_crypt_sha256
#include "musl-crypt-sha256.c"
#undef __crypt_sha256

int engine_mesh_sha256(const unsigned char *data, int length, unsigned char *digest)
{
    if (length < 0 || length > 2883584 || !digest || (!data && length)) return 0;
    struct sha256 context;
    sha256_init(&context);
    sha256_update(&context, length ? data : (const unsigned char *)"", (unsigned long)length);
    sha256_sum(&context, digest);
    return 1;
}
