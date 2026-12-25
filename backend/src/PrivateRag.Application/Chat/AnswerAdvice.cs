namespace PrivateRag.Application.Chat;

using PrivateRag.Domain.Enums;

/// <summary>
/// Vault spec §7.2: answers about medical, tax or legal documents carry a short note that they are
/// a summary of the user's documents, not advice. Added by the server from the cited document types,
/// so the model cannot forget it.
/// </summary>
public static class AnswerAdvice
{
    public const string MedicalTaxNote = "This is a summary of your documents, not medical or tax advice.";
    public const string LegalNote = "This is a summary of your documents, not legal advice.";

    /// <summary>The note for the cited document types, or null when none of them needs one.</summary>
    public static string? For(IEnumerable<string>? citedDocTypes)
    {
        ArgumentNullException.ThrowIfNull(citedDocTypes);

        var medicalOrTax = false;
        var legal = false;
        foreach (var name in citedDocTypes)
        {
            if (!Enum.TryParse<DocumentType>(name, ignoreCase: true, out var type))
            {
                continue;
            }

            if (Privacy.PrivacyPolicy.IsRestricted(type))
            {
                medicalOrTax = true;
            }
            else if (type is DocumentType.Contract or DocumentType.Lease)
            {
                legal = true;
            }
        }

        return (medicalOrTax, legal) switch
        {
            (true, true) => MedicalTaxNote + " " + LegalNote,
            (true, false) => MedicalTaxNote,
            (false, true) => LegalNote,
            _ => null,
        };
    }
}
