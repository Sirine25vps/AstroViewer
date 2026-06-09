// Bibliothèques utilisées 
using System;                          // Types de base (DateTime, Exception, etc.)
using System.Globalization;            // Formats de date et nombres selon la langue (fr-FR)
using System.IO;                       // Lecture/écriture de fichiers (créer interface_astro.html)
using System.Net.Http;                 // Envoyer des requêtes HTTP vers les APIs
using System.Text.Json;                // Convertir le JSON reçu en objets C#
using System.Text.Json.Serialization; // Lier les noms JSON ("title") aux propriétés C# (Title)
using System.Threading.Tasks;        // async/await pour attendre les réponses réseau
using AstroViewer;                     // Nos classes AstroData, IssData, etc.

// Message affiché dans la console pendant le chargement
Console.WriteLine("Récupération des données stellaires en cours...");

// HttpClient = notre "navigateur" interne pour appeler les APIs
using HttpClient client = new HttpClient();
client.Timeout = TimeSpan.FromSeconds(30); // Abandonner si une API met plus de 30 secondes

// URL de l'API NASA : image du jour (APOD = Astronomy Picture Of the Day)
string nasaApiKey = LireCleNasa("secrets.env");
string apodUrl = $"https://api.nasa.gov/planetary/apod?api_key={nasaApiKey}";
// URL de l'API Open Notify : position actuelle de l'ISS
string issUrl = "http://api.open-notify.org/iss-now.json";

try
{
    // Lance les 2 requêtes en parallèle (plus rapide qu'une après l'autre)
    Task<string> apodTask = client.GetStringAsync(apodUrl);
    Task<string> issTask = client.GetStringAsync(issUrl);

    // Attend que les deux réponses soient arrivées
    await Task.WhenAll(apodTask, issTask);

    // Transforme le JSON NASA en objet AstroData (?? new = objet vide si échec)
    AstroData donneeNasa = JsonSerializer.Deserialize<AstroData>(apodTask.Result) ?? new AstroData();
    // Transforme le JSON ISS en objet IssData
    IssData iss = JsonSerializer.Deserialize<IssData>(issTask.Result) ?? new IssData();

    // Traduit le titre et la description de l'anglais vers le français
    string titreFr = await TraduireAsync(client, donneeNasa.Title);
    string descriptionFr = await TraduireAsync(client, donneeNasa.Explanation);
    // Convertit "2026-05-29" en "vendredi 29 mai 2026"
    string dateFr = FormaterDateFr(donneeNasa.Date);
    // Si c'est une vidéo, on prend la miniature ; sinon l'image normale
    string imageUrl = donneeNasa.MediaType == "video" ? donneeNasa.ThumbnailUrl : donneeNasa.Url;
    // Lien HD si disponible, sinon on garde l'image standard
    string hdUrl = string.IsNullOrWhiteSpace(donneeNasa.HdUrl) ? imageUrl : donneeNasa.HdUrl;
    bool estVideo = donneeNasa.MediaType == "video"; // true = afficher une iframe au lieu d'une image

    // Construit tout le code HTML de la page avec nos données
    string htmlContent = GenererHtml(
        titreFr,
        descriptionFr,
        dateFr,
        imageUrl,
        hdUrl,
        estVideo,
        donneeNasa.Copyright,
        iss);

    // Chemin du fichier HTML qui sera créé dans le dossier du projet
    string filePath = "interface_astro.html";
    // Écrit le HTML dans le fichier (écrase l'ancien à chaque lancement)
    File.WriteAllText(filePath, htmlContent);

    Console.WriteLine("Ouverture de l'interface visuelle...");
    // Ouvre le fichier HTML dans le navigateur par défaut de Windows
    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = filePath, UseShellExecute = true });
}
catch (Exception ex)
{
    // Affiche l'erreur si internet est coupé, API indisponible, etc.
    Console.WriteLine($"Erreur : {ex.Message}");
}

// Lit la clé NASA depuis secrets.env (fichier local, ignoré par git)
static string LireCleNasa(string cheminFichier)
{
    if (!File.Exists(cheminFichier))
        throw new FileNotFoundException(
            $"Fichier '{cheminFichier}' introuvable. Copiez 'secrets.env.example' en 'secrets.env' et mettez-y votre clé API.");

    foreach (string ligne in File.ReadAllLines(cheminFichier))
    {
        string l = ligne.Trim();
        if (l.Length == 0 || l.StartsWith('#'))
            continue;

        if (l.StartsWith("NASA_API_KEY=", StringComparison.OrdinalIgnoreCase))
            return l["NASA_API_KEY=".Length..].Trim();
    }

    throw new InvalidOperationException("NASA_API_KEY introuvable dans secrets.env");
}

// --- Traduction anglais → français via l'API gratuite MyMemory ---
static async Task<string> TraduireAsync(HttpClient client, string texte)
{
    if (string.IsNullOrWhiteSpace(texte))
        return string.Empty; // Rien à traduire

    try
    {
        const int maxChunk = 450; // L'API accepte max ~500 caractères par requête
        var morceaux = new List<string>(); // Liste des morceaux traduits
        string reste = texte; // Texte restant à traduire

        // Découpe le texte long en plusieurs morceaux et traduit chacun
        while (reste.Length > 0)
        {
            // Prend un morceau de 450 car. max, coupé proprement au dernier espace
            string morceau = reste.Length <= maxChunk ? reste : CouperAuDernierEspace(reste, maxChunk);
            // Retire le morceau traduit du texte restant
            reste = reste.Length <= maxChunk ? "" : reste[morceau.Length..].TrimStart();

            // Construit l'URL de traduction (EscapeDataString sécurise les caractères spéciaux)
            string url = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(morceau)}&langpair=en|fr";
            string json = await client.GetStringAsync(url);
            using JsonDocument doc = JsonDocument.Parse(json);
            // Extrait le texte traduit depuis la réponse JSON
            string? traduit = doc.RootElement.GetProperty("responseData").GetProperty("translatedText").GetString();
            morceaux.Add(string.IsNullOrWhiteSpace(traduit) ? morceau : traduit);
        }

        return string.Join(" ", morceaux); // Reassemble tous les morceaux traduits
    }
    catch
    {
        return texte; // En cas d'échec, on garde le texte original en anglais
    }
}

// Coupe un texte à la longueur max, sans couper un mot au milieu
static string CouperAuDernierEspace(string texte, int max)
{
    if (texte.Length <= max)
        return texte;

    int index = texte.LastIndexOf(' ', max); // Dernier espace avant la limite
    return index > 0 ? texte[..index] : texte[..max]; // Coupe au mot ou brut si pas d'espace
}

// Transforme une date ISO ("2026-05-29") en format français lisible
static string FormaterDateFr(string dateIso)
{
    if (!DateTime.TryParse(dateIso, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date))
        return dateIso; // Si la date est invalide, on la renvoie telle quelle

    CultureInfo fr = CultureInfo.GetCultureInfo("fr-FR");
    return date.ToString("dddd d MMMM yyyy", fr); // ex: "vendredi 29 mai 2026"
}

// Génère la page HTML complète avec les données reçues ---
static string GenererHtml(
    string titre,
    string description,
    string date,
    string imageUrl,
    string hdUrl,
    bool estVideo,
    string copyright,
    IssData iss)
{
    // HtmlEncode convertit < > & en entités HTML pour éviter les bugs d'affichage
    string titreSafe = System.Net.WebUtility.HtmlEncode(titre);
    string descriptionSafe = System.Net.WebUtility.HtmlEncode(description);
    string dateSafe = System.Net.WebUtility.HtmlEncode(date);
    string copyrightSafe = System.Net.WebUtility.HtmlEncode(copyright);

    // L'API ISS renvoie lat/lon en texte ("-41.21") → on les convertit en nombres
    double.TryParse(iss.IssPosition.Latitude, NumberStyles.Float, CultureInfo.InvariantCulture, out double latVal);
    double.TryParse(iss.IssPosition.Longitude, NumberStyles.Float, CultureInfo.InvariantCulture, out double lonVal);
    string lat = latVal.ToString("F2", CultureInfo.InvariantCulture); // 2 décimales
    string lon = lonVal.ToString("F2", CultureInfo.InvariantCulture);

    // Bloc HTML pour l'image ou la vidéo (selon le type de média NASA du jour)
    string mediaHtml = estVideo
        ? $@"<div class='media-wrap video-wrap'>
                <iframe src='{imageUrl}' title='{titreSafe}' allowfullscreen></iframe>
           </div>"
        : $@"<div class='media-wrap'>
                <img src='{imageUrl}' alt='{titreSafe}' loading='eager'>
                <a class='hd-link' href='{hdUrl}' target='_blank' rel='noopener'>Voir en haute définition ↗</a>
           </div>";

    // Affiche le copyright seulement s'il existe (certaines images n'en ont pas)
    string copyrightHtml = string.IsNullOrWhiteSpace(copyright)
        ? ""
        : $"<p class='copyright'>© {copyrightSafe}</p>";

    // chaîne multiligne où {{variable}} est remplacé par sa valeur C#
    // Le bloc ci-dessous contient tout le HTML/CSS/JS de la page web
    return $$"""
<!DOCTYPE html>
<html lang="fr">
<head>
    <meta charset="UTF-8">
    <meta name="viewport" content="width=device-width, initial-scale=1.0">
    <title>AstroViewer — Observatoire du jour</title>
    <link rel="preconnect" href="https://fonts.googleapis.com">
    <link rel="preconnect" href="https://fonts.gstatic.com" crossorigin>
    <link href="https://fonts.googleapis.com/css2?family=Poppins:wght@400;500;600;700&display=swap" rel="stylesheet">
    <style>
        * { margin: 0; padding: 0; box-sizing: border-box; }

        :root {
            --space-deep: #060818;
            --space-mid: #0d1230;
            --space-glow: #1e1b4b;
            --card: rgba(15, 20, 45, 0.75);
            --card-text: #1e2648;
            --card-text-border: rgba(165, 180, 252, 0.22);
            --card-solid: #0f1429;
            --text: #eef2ff;
            --text-muted: #b0bdd0;
            --accent: #a5b4fc;
            --accent-bright: #c4b5fd;
            --accent-soft: rgba(99, 102, 241, 0.18);
            --border: rgba(165, 180, 252, 0.15);
            --shadow: 0 8px 40px rgba(0, 0, 0, 0.45);
            --nebula: rgba(88, 28, 135, 0.25);
        }

        body {
            font-family: 'Poppins', sans-serif;
            background:
                radial-gradient(ellipse 80% 60% at 20% 10%, rgba(67, 56, 202, 0.35) 0%, transparent 55%),
                radial-gradient(ellipse 70% 50% at 85% 80%, rgba(109, 40, 217, 0.28) 0%, transparent 50%),
                radial-gradient(ellipse 50% 40% at 60% 40%, rgba(30, 58, 138, 0.2) 0%, transparent 45%),
                linear-gradient(175deg, var(--space-deep) 0%, var(--space-mid) 45%, var(--space-glow) 100%);
            min-height: 100vh;
            color: var(--text);
            overflow-x: hidden;
        }

        #stars {
            position: fixed;
            inset: 0;
            pointer-events: none;
            z-index: 0;
        }

        .page {
            position: relative;
            z-index: 1;
            max-width: 1200px;
            margin: 0 auto;
            padding: 32px 20px 48px;
        }

        header {
            text-align: center;
            margin-bottom: 36px;
        }

        .logo {
            display: inline-flex;
            align-items: center;
            gap: 10px;
            font-size: 13px;
            font-weight: 700;
            letter-spacing: 1.2px;
            text-transform: uppercase;
            color: var(--accent-bright);
            background: var(--accent-soft);
            border: 1px solid var(--border);
            padding: 8px 18px;
            border-radius: 999px;
            margin-bottom: 16px;
            backdrop-filter: blur(12px);
        }

        header h1 {
            font-size: clamp(28px, 5vw, 42px);
            font-weight: 700;
            letter-spacing: -0.5px;
            line-height: 1.15;
            margin-bottom: 8px;
            background: linear-gradient(135deg, #ffffff 0%, var(--accent) 60%, var(--accent-bright) 100%);
            -webkit-background-clip: text;
            -webkit-text-fill-color: transparent;
            background-clip: text;
        }

        .date-line {
            font-size: 16px;
            color: var(--text-muted);
            text-transform: capitalize;
        }

        .main-col {
            max-width: 960px;
            margin: 0 auto;
            display: flex;
            flex-direction: column;
            align-items: center;
            gap: 24px;
        }

        .card {
            background: var(--card);
            backdrop-filter: blur(16px);
            -webkit-backdrop-filter: blur(16px);
            border: 1px solid var(--border);
            border-radius: 24px;
            box-shadow: var(--shadow);
            overflow: hidden;
            width: 100%;
        }

        .card-media {
            width: 100%;
        }

        .media-wrap {
            position: relative;
            background: #0d1117;
            display: flex;
            justify-content: center;
            align-items: center;
        }

        .media-wrap img {
            width: 100%;
            max-height: 75vh;
            height: auto;
            display: block;
            object-fit: contain;
        }

        .video-wrap iframe {
            width: 100%;
            max-height: 75vh;
            aspect-ratio: 16 / 9;
            border: none;
            display: block;
        }

        .hd-link {
            position: absolute;
            bottom: 16px;
            right: 16px;
            background: rgba(15, 20, 45, 0.85);
            color: var(--accent-bright);
            font-size: 13px;
            font-weight: 600;
            padding: 8px 14px;
            border-radius: 10px;
            text-decoration: none;
            border: 1px solid var(--border);
            backdrop-filter: blur(8px);
            transition: transform 0.2s, box-shadow 0.2s;
        }

        .hd-link:hover {
            transform: translateY(-2px);
            box-shadow: 0 4px 20px rgba(165, 180, 252, 0.25);
        }

        .sidebar {
            display: none;
        }

        /* ISS — onglet fixe à droite ; le panneau s'ouvre vers la gauche au survol */
        .iss-widget {
            position: fixed;
            right: 0;
            top: 50%;
            transform: translateY(-50%);
            z-index: 100;
            display: flex;
            flex-direction: row-reverse;
            align-items: stretch;
        }

        .iss-trigger {
            display: flex;
            flex-direction: column;
            align-items: center;
            justify-content: center;
            gap: 10px;
            background: var(--card);
            backdrop-filter: blur(16px);
            border: 1px solid var(--border);
            border-right: none;
            border-radius: 16px 0 0 16px;
            padding: 18px 12px;
            box-shadow: -4px 0 24px rgba(0, 0, 0, 0.4);
            cursor: pointer;
            writing-mode: vertical-rl;
            text-orientation: mixed;
            font-size: 12px;
            font-weight: 700;
            letter-spacing: 1px;
            text-transform: uppercase;
            color: var(--accent-bright);
            min-height: 120px;
            transition: opacity 0.25s ease;
        }

        .iss-trigger .pulse {
            writing-mode: horizontal-tb;
            margin: 0;
        }

        .iss-panel {
            width: 0;
            overflow: hidden;
            opacity: 0;
            background: var(--card);
            backdrop-filter: blur(16px);
            border: 1px solid var(--border);
            border-right: none;
            border-radius: 16px 0 0 16px;
            box-shadow: -8px 0 32px rgba(0, 0, 0, 0.5);
            transition: width 0.4s ease, opacity 0.4s ease, padding 0.4s ease;
            padding: 0;
        }

        .iss-widget:hover .iss-panel {
            width: 270px;
            opacity: 1;
            padding: 24px;
        }

        .iss-widget:hover .iss-trigger {
            opacity: 0.6;
        }

        .iss-panel h2 {
            font-size: 13px;
            font-weight: 700;
            text-transform: uppercase;
            letter-spacing: 0.8px;
            color: var(--accent-bright);
            margin-bottom: 10px;
            display: flex;
            align-items: center;
        }

        .iss-panel > p {
            font-size: 14px;
            line-height: 1.55;
            color: var(--text-muted);
            margin-bottom: 14px;
        }

        .description-card,
        .info-card {
            background: var(--card-text);
            border: 1px solid var(--card-text-border);
            box-shadow: 0 8px 32px rgba(0, 0, 0, 0.35), inset 0 1px 0 rgba(255, 255, 255, 0.06);
        }

        .description-card {
            padding: 28px 32px;
        }

        .info-card {
            padding: 24px;
        }

        .info-card h2 {
            font-size: 13px;
            font-weight: 700;
            text-transform: uppercase;
            letter-spacing: 0.8px;
            color: var(--accent-bright);
            margin-bottom: 12px;
        }

        .description-card h2 {
            font-size: 20px;
            font-weight: 700;
            margin-bottom: 14px;
            color: var(--text);
        }

        .description-card p {
            font-size: 16px;
            line-height: 1.75;
            color: var(--text-muted);
        }

        .iss-grid {
            display: grid;
            grid-template-columns: 1fr 1fr;
            gap: 12px;
            margin-top: 4px;
        }

        .iss-stat {
            background: var(--accent-soft);
            border-radius: 14px;
            padding: 14px;
            text-align: center;
        }

        .iss-stat .label {
            font-size: 11px;
            font-weight: 600;
            text-transform: uppercase;
            letter-spacing: 0.6px;
            color: var(--text-muted);
            margin-bottom: 4px;
        }

        .iss-stat .value {
            font-size: 22px;
            font-weight: 700;
            color: var(--accent-bright);
        }

        .iss-stat .unit {
            font-size: 13px;
            font-weight: 500;
            color: var(--text-muted);
        }

        .pulse {
            display: inline-block;
            width: 10px;
            height: 10px;
            background: #22c55e;
            border-radius: 50%;
            margin-right: 8px;
            flex-shrink: 0;
            animation: blink 3.5s ease-in-out infinite;
        }

        @keyframes blink {
            0%, 100% { opacity: 1; box-shadow: 0 0 0 0 rgba(34, 197, 94, 0.5); }
            50% { opacity: 0.25; box-shadow: 0 0 8px 2px rgba(34, 197, 94, 0.3); }
        }

        .copyright {
            margin-top: 16px;
            font-size: 13px;
            font-style: italic;
            color: #64748b;
        }

        .fun-fact {
            margin-top: 16px;
            padding: 14px 18px;
            background: linear-gradient(135deg, rgba(67, 56, 202, 0.35) 0%, rgba(109, 40, 217, 0.25) 100%);
            border: 1px solid rgba(165, 180, 252, 0.2);
            border-radius: 14px;
            font-size: 14px;
            line-height: 1.55;
            color: #c7d2fe;
        }

        .fun-fact strong {
            display: block;
            margin-bottom: 4px;
            font-size: 12px;
            text-transform: uppercase;
            letter-spacing: 0.5px;
            color: var(--accent-bright);
        }

        @media (max-width: 900px) {
            .main-col { max-width: 100%; }
            .iss-widget:hover .iss-panel { width: 220px; }
        }
    </style>
</head>
<body>
    <canvas id="stars"></canvas>

    <div class="page">
        <header>
            <div class="logo">🛰 AstroViewer</div>
            <h1>{{titreSafe}}</h1>
            <p class="date-line">{{dateSafe}}</p>
        </header>

        <div class="main-col">
            <div class="card card-media">
                {{mediaHtml}}
            </div>
            <div class="card description-card">
                <h2>À propos de cette image</h2>
                <p>{{descriptionSafe}}</p>
                {{copyrightHtml}}
            </div>
            <div class="card info-card">
                <h2>Le saviez-vous ?</h2>
                <div class="fun-fact">
                    <strong>Fait spatial</strong>
                    L'ISS orbite la Terre à environ 28 000 km/h et effectue 16 tours complets par jour. Les astronautes y voient 16 levers de soleil en 24 heures !
                </div>
            </div>
        </div>
    </div>

    <div class="iss-widget">
        <div class="iss-trigger">
            <span class="pulse"></span>
            ISS en direct
        </div>
        <div class="iss-panel">
            <h2><span class="pulse"></span>ISS en direct</h2>
            <p>Position actuelle de la Station spatiale internationale.</p>
            <div class="iss-grid">
                <div class="iss-stat">
                    <div class="label">Latitude</div>
                    <div class="value">{{lat}}<span class="unit">°</span></div>
                </div>
                <div class="iss-stat">
                    <div class="label">Longitude</div>
                    <div class="value">{{lon}}<span class="unit">°</span></div>
                </div>
            </div>
        </div>
    </div>

    <script>
        (function () {
            const canvas = document.getElementById('stars');
            const ctx = canvas.getContext('2d');
            let stars = [];

            function resize() {
                canvas.width = window.innerWidth;
                canvas.height = window.innerHeight;
                stars = Array.from({ length: 140 }, () => ({
                    x: Math.random() * canvas.width,
                    y: Math.random() * canvas.height,
                    r: Math.random() * 1.6 + 0.2,
                    a: Math.random() * 0.6 + 0.2,
                    speed: Math.random() * 0.012 + 0.003,
                    hue: Math.random() > 0.7 ? '220' : (Math.random() > 0.5 ? '260' : '0')
                }));
            }

            function draw() {
                ctx.clearRect(0, 0, canvas.width, canvas.height);
                stars.forEach(s => {
                    s.y -= s.speed;
                    if (s.y < 0) { s.y = canvas.height; s.x = Math.random() * canvas.width; }
                    ctx.beginPath();
                    ctx.arc(s.x, s.y, s.r, 0, Math.PI * 2);
                    const color = s.hue === '0'
                        ? `rgba(255, 255, 255, ${s.a})`
                        : `rgba(${s.hue === '220' ? '180,200,255' : '196,181,253'}, ${s.a})`;
                    ctx.fillStyle = color;
                    ctx.fill();
                });
                requestAnimationFrame(draw);
            }

            resize();
            draw();
            window.addEventListener('resize', resize);
        })();
    </script>
</body>
</html>
""";
}

// Classes de données (le "moule" pour lire le JSON des APIs) ---
namespace AstroViewer
{
    // Correspond à la réponse JSON de l'API NASA APOD
    public class AstroData
    {
        [JsonPropertyName("title")]          // Nom du champ dans le JSON NASA
        public string Title { get; set; } = string.Empty;

        [JsonPropertyName("url")]
        public string Url { get; set; } = string.Empty;

        [JsonPropertyName("hdurl")]
        public string HdUrl { get; set; } = string.Empty;

        [JsonPropertyName("explanation")]
        public string Explanation { get; set; } = string.Empty;

        [JsonPropertyName("date")]
        public string Date { get; set; } = string.Empty;

        [JsonPropertyName("copyright")]
        public string Copyright { get; set; } = string.Empty;

        [JsonPropertyName("media_type")]     // "image" ou "video"
        public string MediaType { get; set; } = "image";

        [JsonPropertyName("thumbnail_url")]  // Miniature utilisée quand c'est une vidéo
        public string ThumbnailUrl { get; set; } = string.Empty;
    }

    // Correspond à la réponse JSON de l'API ISS
    public class IssData
    {
        [JsonPropertyName("iss_position")]
        public IssPosition IssPosition { get; set; } = new();
    }

    // Latitude et longitude de la Station spatiale internationale
    public class IssPosition
    {
        [JsonPropertyName("latitude")]
        public string Latitude { get; set; } = "0"; // String car l'API renvoie du texte, pas un nombre

        [JsonPropertyName("longitude")]
        public string Longitude { get; set; } = "0";
    }
}
