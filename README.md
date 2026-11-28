<p align="center">
  <img src="smart-tickets-client/public/logo_smart_tickets.png" alt="SMART TICKETS Logo" width="200"/>
</p>
<h1 align="center"> SMART TICKETS</h1>
<p align="center">
  <strong>Plateforme d'Intelligence Prédictive et Analytique pour Helpdesk</strong><br>
   ITANIS - PFA (Projet de Fin d'Année) - ISIMS Sfax 2026
</p>

<p align="center">
  <img src="https://img.shields.io/badge/.NET-8.0-512bd4?style=for-the-badge&logo=dotnet" alt=".NET 8">
  <img src="https://img.shields.io/badge/React-19-61dafb?style=for-the-badge&logo=react" alt="React">
  <img src="https://img.shields.io/badge/SQL%20Server-2022-cc292b?style=for-the-badge&logo=microsoft-sql-server" alt="SQL Server">

  <img src="https://img.shields.io/github/contributors/KhouloudYousfi/SmartTickets?style=for-the-badge&logo=github" alt="Contributors">
</p>

---

##  Contexte du Projet

**SMART TICKETS** est un projet académique de gestion de tickets de support, d'analyse et d'aide à la décision. Le dépôt contient une API ASP.NET Core, un client React et des projets ML.NET. Toute redistribution des marques, données ou autres éléments appartenant à des tiers reste soumise à l'autorisation de leurs titulaires. Le propriétaire du projet autorise l'inclusion des deux paires de modèles canoniques dans ce dépôt GitHub privé ITANIS; cette autorisation ne vaut pas autorisation de publication publique.

Le projet aide à suivre les tickets, anticiper les dépassements SLA et soutenir leur priorisation. Le backend est développé avec .NET 8 et ML.NET; le frontend utilise React et Vite.

Les modèles actifs SLA Risk et Satisfaction sont chargés exclusivement depuis
`Models/SlaRisk/` et `Models/Satisfaction/`, avec un fichier `metadata.json`
adjacent. La résolution runtime passe par `CurrentModelArtifactLocator` et
échoue sans fallback si l'artifact canonique est absent ou invalide.

Les déclencheurs d'entraînement manuel sont réservés aux administrateurs et
disponibles en environnement `Development`. Hors développement, l'API démarre
uniquement avec une clé JWT explicite, une chaîne SQL approuvée et des origines
CORS HTTPS publiques configurées. Les originaux locaux sont refusés hors
`Development`.

## Fonctionnalités implémentées

Les fonctionnalités principales présentes dans le code comprennent :

- Prédiction du risque SLA et de la satisfaction avec ML.NET.
- Priorisation des tickets par TOPSIS et tableaux de bord analytiques et décisionnels.
- Gestion du cycle de vie des tickets et génération de rapports existants.
- Authentification locale; Microsoft Entra ID est facultatif et désactivé par défaut.
- Client React/Vite et API ASP.NET Core organisés en projets distincts.

Les résultats de prédiction dépendent des artefacts canoniques et de leurs métadonnées. Le comportement en cas d'artefact manquant ou incompatible est décrit dans la section [Modèles ML](#modèles-ml).

##  Stack Technique & Architecture

Le code est réparti entre la présentation, le domaine, l'infrastructure et le ML.

| Catégorie | Technologies |
| :--- | :--- |
| **Backend API** | ASP.NET Core 8 Web API |
| **Cœur de Métier (Core)** | C# / .NET 8 |
| **Infrastructure & ORM** | Entity Framework Core 8, SQL Server |
| **Sécurité** | JWT Bearer, BCrypt.Net, Microsoft.Identity.Web |
| **Frontend** | React 19, Vite, Axios |
| **Machine Learning** | ML.NET 3.0, AutoML |

### Graphe d'Architecture (Inversion de Dépendance)

```mermaid
graph TD
    API[" SmartTickets.Api\n(Présentation / Controllers)"]
    INFRA[" SmartTickets.Infrastructure\n(Data / EF Core / Services)"]
    ML[" SmartTickets.ML\n(Machine (AutoML) / Prédictions)"]
    CORE[" SmartTickets.Core\n(Entités pures / Interfaces)"]

    API -.->|Dépend de| CORE
    API -.->|Implémente via DI| INFRA
    INFRA -.->|Implémente les Repositories| CORE
    ML -.->|Consomme les Entités| CORE

    style CORE fill:#4caf50,stroke:#388e3c,stroke-width:3px,color:#fff
    style INFRA fill:#ff9800,stroke:#f57c00,stroke-width:2px,color:#fff
    style API fill:#2196f3,stroke:#1976d2,stroke-width:2px,color:#fff
    style ML fill:#9c27b0,stroke:#7b1fa2,stroke-width:2px,color:#fff
```

##  Structure du Projet
> La solution contient quatre projets applicatifs .NET, un projet de tests .NET et un client React autonome.

<pre>
<a href=".">SmartTickets/</a>
├── <a href="SmartTickets.Api/"> SmartTickets.Api/</a>                # Point d'entrée HTTP (Controllers, Program.cs)
├── <a href="SmartTickets.Core/"> SmartTickets.Core/</a>               # Cœur du métier (Entities, DTOs, Interfaces pures)
├── <a href="SmartTickets.Infrastructure/"> SmartTickets.Infrastructure/</a>     # Persistance & Implémentations (EF Core, AuthService, DbContext)
├── <a href="SmartTickets.ML/"> SmartTickets.ML/</a>                 # Projets d'entraînement et IA ML.NET
├── <a href="smart-tickets-client/"> smart-tickets-client/</a>            # Interface Frontend (React / Vite)
├── <a href="SmartTickets.Tests/"> SmartTickets.Tests/</a>             # Tests de l'application principale
└── <a href="SmartTickets.sln">SmartTickets.sln</a>                 # Solution Visual Studio (hors Worker local)
</pre>

### État de l'audit des dépendances

Lors de la validation de clôture du 19 novembre 2026, `npm audit` et `npm audit --omit=dev` ont chacun signalé zéro avis pour le lockfile contrôlé; l'audit NuGet avec dépendances transitives n'a signalé aucun package vulnérable. `npm explain picomatch` situe les versions verrouillées `4.0.7` et `2.3.2` dans des dépendances de développement; aucun avis Picomatch n'est signalé par l'audit courant. Ces résultats ponctuels ne garantissent pas l'absence de vulnérabilités futures. Aucun override, remplacement ni upgrade forcé n'a été appliqué.

##  Installation & Lancement

### 1. Prérequis
- **.NET 8 SDK** (la solution cible `net8.0`)
- **Node.js `^20.19.0 || >=22.12.0`** (exigence du Vite 8.3.5 verrouillé dans `package-lock.json`)
- **npm** compatible avec le Node choisi
- **SQL Server** uniquement pour l'exécution de l'API et les tests d'intégration SQL
- **Artefacts ML** requis au runtime; voir [Modèles ML](#modèles-ml)

### 2. Cloner le dépôt
```bash
git clone https://github.com/KhouloudYousfi/SmartTickets.git
cd SmartTickets
```

### 3. Configurer et Lancer le Backend (.NET)
- L'API exige `ConnectionStrings:DefaultConnection`; aucune instance SQL locale n'est configurée par défaut. Fournissez explicitement une instance SQL Server approuvée par User Secrets ou variable d'environnement avant de démarrer l'API.
- Pour l'entreprise, utilisez une chaîne approuvée avec TLS (`Encrypt=True`) et validation du certificat (`TrustServerCertificate=False`); faites installer un certificat SQL approuvé plutôt que de désactiver sa vérification.
- En développement, l'API lit la clé JWT depuis les User Secrets du projet (`Jwt:SecretKey`); `SMARTTICKETS_JWT_SECRET` la remplace si elle est définie. Hors développement, seule `SMARTTICKETS_JWT_SECRET` est acceptée. Les fichiers `appsettings` et les autres clés de configuration ne sont pas des sources de secours.
- La clé doit contenir au moins 32 octets UTF-8 et ne pas être vide, un placeholder ou un motif manifestement faible; sinon l'API refuse de démarrer. Ne copiez aucune valeur de clé dans le dépôt.
- Le démarrage de l'API peut accéder à la base configurée. N'utilisez pas une base HelpDesk existante sans autorisation explicite.
- Le schéma est géré par les migrations EF Core dans `SmartTickets.Infrastructure/Migrations`. Appliquez uniquement les migrations approuvées sur une base cible explicitement vérifiée. La migration `RemoveObsoletePredictionFeedbacks` retire exclusivement la table `PredictionFeedbacks`; elle ne crée ni ne recharge de données.

```bash
# Se placer dans le dossier de l'API
cd SmartTickets.Api

# Configurer la chaîne SQL approuvée sans inscrire sa valeur dans le dépôt:
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<CHAINE_APPROUVEE_POUR_LE_SQL_SERVER_INTERNE>"

# Ne démarrer qu'après approbation et préparation de la base par son propriétaire:
dotnet run
```
Pour générer et enregistrer une nouvelle clé locale sous Windows PowerShell,
exécutez le bloc ci-dessous depuis le dossier du dépôt. Il remplace la valeur
User Secrets existante; ne l'exécutez que si une rotation locale est voulue.

```powershell
$secretBytes = New-Object byte[] 48
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
try {
    $rng.GetBytes($secretBytes)
    $jwtSecret = [Convert]::ToBase64String($secretBytes)
    dotnet user-secrets set "Jwt:SecretKey" $jwtSecret --project .\SmartTickets.Api\SmartTickets.Api.csproj
}
finally {
    [Array]::Clear($secretBytes, 0, $secretBytes.Length)
    $rng.Dispose()
    Remove-Variable jwtSecret, secretBytes, rng -ErrorAction SilentlyContinue
}
```
La chaîne doit préciser un serveur et une base. La politique de démarrage
n'exécute pas de migration ni de seed. Pour une configuration par environnement, utilisez
`ConnectionStrings__DefaultConnection` sans inscrire de credentials dans Git.
La base et son schéma doivent être préparés par leur propriétaire selon une
procédure approuvée.

Pour vérifier les migrations EF Core déjà appliquées, puis appliquer uniquement
celles approuvées sur la base configurée:
```powershell
dotnet ef migrations list --project SmartTickets.Infrastructure\SmartTickets.Infrastructure.csproj --startup-project SmartTickets.Api\SmartTickets.Api.csproj --context AppDbContext
dotnet ef database update --project SmartTickets.Infrastructure\SmartTickets.Infrastructure.csproj --startup-project SmartTickets.Api\SmartTickets.Api.csproj --context AppDbContext
```
Ne lancez pas ces commandes sur une base de production ou `db_helpdesk` sans
avoir vérifié explicitement le serveur, la base, les migrations en attente et
leurs sauvegardes.

La connexion `DefaultConnection` sert à l'API et à l'extraction Satisfaction.
L'extraction SlaRisk utilise actuellement une fabrique distincte, gardée sur
`localhost/db_helpdesk`; changer `DefaultConnection` ne redirige pas cette
extraction. Ne lancez pas l'entraînement ou l'extraction SlaRisk sur une base
d'entreprise sans revoir séparément cette fabrique et obtenir l'approbation du
propriétaire de la base.

Swagger est activé uniquement en environnement `Development`, à `/swagger`.
Le schéma Bearer est de type HTTP; dans « Authorize », collez le JWT brut sans
préfixe `Bearer`, que l'interface ajoute elle-même. La page et cet en-tête ont
été vérifiés après résolution de la compatibilité OpenAPI. Aucun démarrage de
l'application ni aucune connexion base de données n'est garanti par les
vérifications de build décrites ici.

Les autres paramètres peuvent être fournis via configuration ASP.NET Core ou
variables d'environnement, sans valeur secrète dans ce fichier:

| Paramètre | Utilisation |
| --- | --- |
| `SMARTTICKETS_JWT_SECRET` | Clé JWT, requise, au moins 32 octets UTF-8 |
| `SMARTTICKETS_JWT_ISSUER` / `SMARTTICKETS_JWT_AUDIENCE` | Émetteur et audience JWT (valeurs par défaut définies par l'application) |
| `SMARTTICKETS_JWT_ACCESS_MINUTES` | Durée du jeton d'accès, de 1 à 60 minutes |
| `Auth__RestrictedDomain` | Restriction facultative du domaine des adresses lors du provisionnement local; le domaine ne prouve ni l'autorisation de la personne ni la propriété de l'adresse. |
| `AzureAd__Enabled` | Microsoft Login; `false` par défaut, aucune configuration Entra n'est exigée lorsque désactivé |
| `SMARTTICKETS_AZUREAD_CLIENT_ID` / `SMARTTICKETS_AZUREAD_TENANT_ID` | IDs publics d'application et de tenant; requis uniquement lorsque Microsoft Login est activé |
| `AzureAd__InstanceMode` | `SingleInstance` ou `MultiInstance`; requis hors développement si Microsoft Login est activé. Le mode multi-instance est refusé tant qu'un cache de rejeu partagé n'est pas intégré |
| `VITE_API_URL` | URL publique de l'API côté client |
| `VITE_AZURE_LOGIN_ENABLED`, `VITE_AZURE_CLIENT_ID`, `VITE_AZURE_TENANT_ID` | Active l'interface Microsoft uniquement avec des IDs valides correspondants à l'API; désactivée par défaut. Aucune valeur secrète ne doit utiliser le préfixe `VITE_` |
| `AllowedOrigins__0`, `AllowedOrigins__1`... | Origines HTTPS exactes autorisées pour CORS/CSRF hors développement |

### 4. Configurer et Lancer le Frontend (React)
Dans un nouveau terminal :
```bash
# Se placer dans le dossier du client React
cd smart-tickets-client

# Installer exactement les dépendances verrouillées
npm ci

# Lancer le serveur de développement Vite
npm run dev
```
Ouvrez l'adresse indiquée par Vite (habituellement `http://localhost:5173`). Le client utilise `VITE_API_URL` (par défaut `http://localhost:5177/api`). Microsoft Login reste masqué sans opt-in et IDs Entra valides; n'activez pas ces paramètres tant que l'entreprise n'a pas fourni son tenant et son inscription d'application. Aucun secret ne doit être placé dans les variables `VITE_*`.

### Provisionnement local des comptes

SmartTickets n'expose aucune route d'auto-inscription. Tous les utilisateurs autorisés ont les mêmes droits applicatifs; il n'existe pas de rôle `Admin` ni de privilège accordé selon l'adresse e-mail. L'authentification locale n'accepte que les comptes actifs et vérifiés. Chaque requête protégée revalide en base que le compte existe et reste actif; les comptes locaux doivent aussi rester vérifiés. Une désactivation ou le retrait de la vérification bloque immédiatement les JWT déjà émis. Un changement de mot de passe révoque les jetons de renouvellement, mais les JWT déjà émis restent valides jusqu'à leur expiration, configurée entre 1 et 60 minutes.

Le provisionnement est une opération locale réservée à l'opérateur. Avant d'exécuter l'outil, configurez `ConnectionStrings__DefaultConnection` dans l'environnement local protégé vers la base autorisée. Avant tout accès à la base, l'outil affiche le serveur et le nom de la base configurés et exige une confirmation explicite `YES`. L'outil ne reçoit ni mot de passe utilisateur ni chaîne de connexion en arguments. N'inscrivez aucune valeur sensible dans Git ou les journaux. Le premier compte et les comptes autorisés suivants se créent avec la même commande :

```powershell
dotnet run --project tools\account_provisioning\SmartTickets.AccountProvisioning.csproj -- provision
```

La commande demande l'e-mail, le nom, le prénom, deux saisies masquées du mot de passe, puis des confirmations distinctes de l'autorisation de la personne et de la vérification de son adresse par un canal de confiance. Elle stocke un hash BCrypt. La restriction facultative `Auth__RestrictedDomain` ne remplace jamais ces confirmations.

Chaque requête portant un JWT vérifie aussi en base que le compte existe toujours et est actif; les comptes locaux doivent demeurer vérifiés. Une erreur de lecture SQL fait échouer la validation: le jeton n'est pas accepté.

Pour examiner les comptes en attente sans les activer :

```powershell
dotnet run --project tools\account_provisioning\SmartTickets.AccountProvisioning.csproj -- list-pending
```

Après vérification de l'identité, de l'autorisation et de l'adresse, l'opérateur peut approuver explicitement un compte en attente; la commande exige un nouveau mot de passe et ne fait pas confiance à celui fourni lors de l'inscription historique :

```powershell
dotnet run --project tools\account_provisioning\SmartTickets.AccountProvisioning.csproj -- approve-pending
```

Pour remplacer de manière contrôlée le mot de passe d'un compte local actif et vérifié, notamment un ancien compte dont le secret n'est pas un hash BCrypt valide; l'opération révoque les refresh tokens et invalide aussi les JWT d'accès déjà émis :

```powershell
dotnet run --project tools\account_provisioning\SmartTickets.AccountProvisioning.csproj -- reset-password
```

Microsoft Entra reste désactivé par défaut et différé jusqu'à approbation et configuration ITANIS. Une identité Microsoft inconnue n'est jamais provisionnée automatiquement; la liaison exige un compte local déjà approuvé.

### Ticket lifecycle facultatif

Le worker TicketLifecycle, sa suite de tests, sa configuration et ses scripts
opérationnels sont des éléments locaux de démonstration et ne font pas partie de
la solution publique actuelle.
L'API principale ne référence ni n'enregistre ce worker; un checkout GitHub ne
permet donc pas de le compiler ou de l'exécuter. N'activez pas localement un worker
contre une base de données sans autorisation explicite.

L'API n'exécute pas l'initialisation historique au démarrage. `SeedData.cs` est
un fichier local non suivi, ignoré par Git et exclu de la compilation. Il
contient un générateur synthétique et des opérations destructrices; ne l'exécutez
pas et ne l'incluez pas dans une publication publique.

Compiler et lancer les tests de l'application principale :

```powershell
dotnet build SmartTickets.sln --configuration Release
dotnet test SmartTickets.sln --configuration Release
```

Les quatre tests d'intégration SQL de rotation des refresh tokens écrivent puis
nettoient des données de test. Ils n'acceptent que le serveur local et une base
jetable nommée `SmartTickets_RefreshTokenTests`, configurée par
`SMARTTICKETS_TEST_SQLSERVER`; ne dirigez jamais cette variable vers
`db_helpdesk` ou une base d'entreprise. Deux autres tests SQL sont en lecture
seule, mais leur fabrique est également liée au SQL Server local; ils sont
désactivés par défaut et nécessitent
`SMARTTICKETS_RUN_LOCALHOST_READONLY_SQL_INTEGRATION=1`. Des tests historiques
peuvent aussi dépendre de pièces justificatives non distribuées. La commande de
test n'est donc pas une garantie que toute la suite passe dans un checkout
public.

Une clôture du lifecycle calcule la durée de résolution, le temps agent et le
coût selon les règles du domaine. Elle conserve une note existante et n'invente
pas de note de satisfaction si le ticket n'en possède pas.

### Configuration locale

L'API possède déjà un `UserSecretsId`. En développement, stockez la clé JWT et
la chaîne de connexion autorisée avec `dotnet user-secrets`; les commandes
ci-dessus utilisent uniquement des placeholders. La configuration d'un
fournisseur de secrets pour la production n'est pas fournie par ce dépôt.

---

##  Auteurs

| Auteur | Rôle | GitHub |
| :--- | :--- | :--- |
| **Khawla Yousfi** | Système & Frontend React | [![GitHub](https://img.shields.io/badge/GitHub-KhawlaYousfi-181717?style=flat-square&logo=github)](https://github.com/KhawlaYousfi) |
| **Khouloud Yousfi** | Backend .NET & Data Base | [![GitHub](https://img.shields.io/badge/GitHub-KhouloudYousfi-181717?style=flat-square&logo=github)](https://github.com/KhouloudYousfi) |

## Modèles ML

L'API cherche les artefacts canoniques ici :

- `Models/SlaRisk/model.zip` et son `Models/SlaRisk/metadata.json`
- `Models/Satisfaction/model.zip` et son `Models/Satisfaction/metadata.json`

Le runtime valide les métadonnées et le modèle chargé. Il échoue explicitement si un artefact requis est absent, invalide ou incompatible; aucun ancien chemin de secours n'est utilisé. Les quatre fichiers canoniques sont inclus dans ce dépôt privé conformément à la décision explicite du propriétaire du projet. Leur inclusion ne certifie pas la qualité de production des modèles.

Les artefacts actuels ne sont pas déclarés certifiés Production. Les métadonnées
associées aux modèles fournissent les informations disponibles sur leurs
versions et leur évaluation.

## Licence et droits

Le dépôt contient un fichier [LICENSE](./LICENSE) avec un texte MIT et une
mention de copyright ITANIS. La présence de ce fichier ne prouve pas à elle
seule que tous les contributeurs ont l'autorité de concéder ces droits. Les
droits de redistribution publique du logo, de la marque, des données et des
documents académiques doivent être confirmés auprès de leurs titulaires.

**Encadrement :**
<a href="https://www.itanis.tn/" target="_blank">
  <img src="https://img.shields.io/badge/ITANIS-IT_Any_Solution-F05A28?style=for-the-badge" alt="ITANIS">
</a>

**Établissement :**
<a href="https://isimsf.rnu.tn/" target="_blank">
  <img src="https://img.shields.io/badge/ISIMS-Sfax-1E90FF?style=for-the-badge" alt="ISIMS">
</a>

---

<p align="center">
  <i>© 2026 ITANIS — SMART TICKETS</i>
</p>
