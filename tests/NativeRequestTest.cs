using System;
using System.Text;
using BMW.Rheingold.CoreFramework.Sec4Diag;
using Bridge.IstaManualAuth;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class NativeRequestTest
{
    private static int count;

    private static void Check(bool value, string label)
    {
        if (!value) throw new InvalidOperationException(label);
        count++;
        Console.WriteLine("PASS " + label);
    }

    private static bool BytesEqual(byte[] first, byte[] second)
    {
        if (first.Length != second.Length) return false;
        for (int index = 0; index < first.Length; index++)
            if (first[index] != second[index]) return false;
        return true;
    }

    private static AuthRequest CompareNativeSerialization(Sec4DiagRequestData native, string label)
    {
        // Mirror PostRequest's serialization and encoding without invoking its HTTP path.
        string expectedText = JsonConvert.SerializeObject(native, Formatting.Indented);
        byte[] expectedBytes = Encoding.UTF8.GetBytes(expectedText);
        AuthRequest request = AuthRequest.FromSec4Diag(native);
        Check(String.Equals(request.Payload, expectedText, StringComparison.Ordinal),
            label + " matches native indented JSON text");
        Check(BytesEqual(request.PayloadBytes, expectedBytes),
            label + " matches native UTF-8 request bytes");
        Check(expectedBytes.Length > 0 && expectedBytes[0] == (byte)'{',
            label + " native UTF-8 body has no BOM");
        return request;
    }

    internal static int Run()
    {
        count = 0;
        Sec4DiagRequestData empty = new Sec4DiagRequestData();
        Check(empty.Vin17 == null && empty.CertReqProfile == null &&
            empty.PublicKey == null && empty.ProofOfPossession == null,
            "native DTO empty constructor retains null defaults");
        AuthRequest emptyRequest = CompareNativeSerialization(empty, "empty native DTO");
        Check(emptyRequest.Vin == String.Empty, "empty native VIN is represented consistently");

        ProofOfPossession proof = new ProofOfPossession();
        Check(proof.SignatureType == null && proof.Signature == null,
            "native proof DTO empty constructor retains null defaults");
        proof.SignatureType = "SYNTHETIC_SIGNATURE_TYPE";
        proof.Signature = "synthetic-signature+/=\r\n第二行";

        Sec4DiagRequestData populated = new Sec4DiagRequestData();
        populated.Vin17 = "TEST0000000000000";
        populated.CertReqProfile = "SYNTHETIC_PROFILE";
        populated.PublicKey = "synthetic-public-key+/=\r\n\"quoted\"\\终行";
        populated.ProofOfPossession = proof;
        Check(populated.Vin17 == "TEST0000000000000" &&
            populated.CertReqProfile == "SYNTHETIC_PROFILE" &&
            populated.PublicKey == "synthetic-public-key+/=\r\n\"quoted\"\\终行" &&
            Object.ReferenceEquals(populated.ProofOfPossession, proof) &&
            proof.SignatureType == "SYNTHETIC_SIGNATURE_TYPE" &&
            proof.Signature == "synthetic-signature+/=\r\n第二行",
            "native DTO automatic properties preserve synthetic values");

        AuthRequest populatedRequest = CompareNativeSerialization(populated, "populated native DTO");
        Check(populatedRequest.Vin == populated.Vin17,
            "capture reads VIN from native JsonProperty name");
        JObject json = JObject.Parse(populatedRequest.Payload);
        Check(json.Count == 4 && (string)json["vin17"] == populated.Vin17 &&
            (string)json["certReqProfile"] == populated.CertReqProfile &&
            (string)json["publicKey"] == populated.PublicKey,
            "native request includes all root properties without altering text");
        JObject proofJson = json["proofOfPossession"] as JObject;
        Check(proofJson != null && proofJson.Count == 2 &&
            (string)proofJson["signatureType"] == proof.SignatureType &&
            (string)proofJson["signature"] == proof.Signature,
            "native request includes complete proof properties");

        Check(BytesEqual(Encoding.UTF8.GetBytes("{}"), new byte[] { 123, 125 }),
            "Encoding.UTF8.GetBytes does not prepend its UTF-8 preamble");
        return count;
    }
}
