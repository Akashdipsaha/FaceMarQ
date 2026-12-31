namespace FaceMarq.Platform;

public sealed record ConsentWording(string Language, string Name, string Title, IReadOnlyList<string> Points, string Agree);

/// <summary>What somebody agrees to before their face is stored. A new wording needs a new version, which is kept with every consent.</summary>
public static class ConsentWords
{
    public const string Version = "1";

    public static readonly IReadOnlyList<ConsentWording> All =
    [
        new("en", "English", "May we use your face for attendance?",
        [
            "FaceMarQ uses pictures of my face to recognise me when I come and go, and for nothing else.",
            "It stores a pattern of numbers made from my face, my photo, and the pictures taken when I punch. Punch pictures are deleted after some weeks.",
            "Only people who look after attendance at my workplace may see them. They are stored encrypted and are not passed on.",
            "I can take this back at any time. My stored face is then deleted, and I agree with my HR office on another way to punch.",
        ], "I agree"),
        new("hi", "हिन्दी", "क्या हम हाज़िरी के लिए आपके चेहरे का उपयोग कर सकते हैं?",
        [
            "FaceMarQ मेरे चेहरे की तस्वीरों का उपयोग केवल मेरे आने-जाने पर मुझे पहचानने के लिए करता है, और किसी काम के लिए नहीं।",
            "इसमें मेरे चेहरे से बने अंकों का एक पैटर्न, मेरी फ़ोटो और हाज़िरी के समय ली गई तस्वीरें रखी जाती हैं। हाज़िरी की तस्वीरें कुछ हफ़्तों बाद मिटा दी जाती हैं।",
            "इन्हें केवल मेरे काम की जगह पर हाज़िरी देखने वाले लोग देख सकते हैं। ये कूटबद्ध रूप में सुरक्षित रहती हैं और किसी को दी नहीं जातीं।",
            "मैं यह सहमति कभी भी वापस ले सकता या सकती हूँ। तब मेरा रखा गया चेहरा मिटा दिया जाएगा और मैं एच.आर. कार्यालय से हाज़िरी का दूसरा तरीका तय करूँगा या करूँगी।",
        ], "मैं सहमत हूँ"),
        new("bn", "বাংলা", "হাজিরার জন্য আমরা কি আপনার মুখের ছবি ব্যবহার করতে পারি?",
        [
            "FaceMarQ আমার মুখের ছবি শুধু আসা-যাওয়ার সময় আমাকে চেনার জন্য ব্যবহার করে, অন্য কোনো কাজে নয়।",
            "এতে আমার মুখ থেকে তৈরি সংখ্যার একটি নকশা, আমার ছবি এবং হাজিরার সময় তোলা ছবি রাখা হয়। হাজিরার ছবি কয়েক সপ্তাহ পরে মুছে ফেলা হয়।",
            "শুধু আমার কর্মস্থলে যাঁরা হাজিরা দেখেন তাঁরাই এগুলি দেখতে পারেন। এগুলি সুরক্ষিত সংকেতে রাখা হয় এবং কাউকে দেওয়া হয় না।",
            "আমি যে কোনো সময় এই সম্মতি ফিরিয়ে নিতে পারি। তখন আমার রাখা মুখের তথ্য মুছে ফেলা হবে এবং আমি এইচ.আর. অফিসের সঙ্গে হাজিরার অন্য উপায় ঠিক করব।",
        ], "আমি সম্মত"),
    ];

    public static bool Knows(string? language) => All.Any(l => l.Language == language);
}
