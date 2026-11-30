using System.Security.Cryptography;
using LoanTrail.Api.Privacy;

namespace LoanTrail.Api.Tests.Privacy;

public sealed class PersonalDataCipherTests
{
    private static readonly Guid StreamId = Guid.Parse("0193a000-0000-7000-8000-000000000010");
    private const string Applicant = """{"firstName":"Ayşe","lastName":"Yılmaz","nationalId":"10000000146"}""";

    [Fact]
    public void What_is_encrypted_with_a_key_comes_back_with_the_same_key()
    {
        var key = PersonalDataCipher.NewKey();

        var ciphertext = PersonalDataCipher.Encrypt(key, StreamId, Applicant);

        Assert.DoesNotContain("10000000146", ciphertext);
        Assert.Equal(Applicant, PersonalDataCipher.Decrypt(key, StreamId, ciphertext));
    }

    [Fact]
    public void The_same_text_never_encrypts_to_the_same_bytes_twice()
    {
        var key = PersonalDataCipher.NewKey();

        Assert.NotEqual(
            PersonalDataCipher.Encrypt(key, StreamId, Applicant),
            PersonalDataCipher.Encrypt(key, StreamId, Applicant));
    }

    [Fact]
    public void Another_key_cannot_read_it()
    {
        var ciphertext = PersonalDataCipher.Encrypt(PersonalDataCipher.NewKey(), StreamId, Applicant);

        Assert.ThrowsAny<CryptographicException>(() =>
            PersonalDataCipher.Decrypt(PersonalDataCipher.NewKey(), StreamId, ciphertext));
    }

    [Fact]
    public void Ciphertext_copied_into_another_application_is_refused()
    {
        var key = PersonalDataCipher.NewKey();
        var ciphertext = PersonalDataCipher.Encrypt(key, StreamId, Applicant);

        Assert.ThrowsAny<CryptographicException>(() =>
            PersonalDataCipher.Decrypt(key, Guid.CreateVersion7(), ciphertext));
    }

    [Fact]
    public void A_single_changed_byte_is_detected()
    {
        var key = PersonalDataCipher.NewKey();
        var bytes = Convert.FromBase64String(PersonalDataCipher.Encrypt(key, StreamId, Applicant));
        bytes[^1] ^= 1;

        Assert.ThrowsAny<CryptographicException>(() =>
            PersonalDataCipher.Decrypt(key, StreamId, Convert.ToBase64String(bytes)));
    }
}
