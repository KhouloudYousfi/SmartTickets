<p align="center">
  <img src="smart-tickets-client/public/logo_smart_tickets.png" alt="SMART TICKETS Logo" width="200"/>
</p>
<p align="center">
  <strong>Plateforme intelligente d'analyse, de prédiction et d'aide à la décision pour le support</strong><br>
   ITANIS · ISIMS Sfax · 2026
</p>

<p align="center">
  <img src="https://img.shields.io/github/contributors/KhouloudYousfi/SmartTickets?style=for-the-badge&logo=github" alt="Contributors">
  <img src="https://img.shields.io/badge/ASP.NET_Core-8.0-512bd4?style=for-the-badge&logo=dotnet" alt="ASP.NET Core 8">
  <img src="https://img.shields.io/badge/ML.NET-3.0.1-512bd4?style=for-the-badge&logo=dotnet" alt="ML.NET 3.0.1">
  <img src="https://img.shields.io/badge/React-19.2.7-61dafb?style=for-the-badge&logo=react" alt="React 19.2.7">
  <img src="https://img.shields.io/badge/TypeScript-6.0.x-3178c6?style=for-the-badge&logo=typescript" alt="TypeScript 6">
  <img src="https://img.shields.io/badge/Vite-8.3.5-646cff?style=for-the-badge&logo=vite" alt="Vite 8.3.5">
  <img src="https://img.shields.io/badge/SQL_Server-Database-cc292b?style=for-the-badge&logo=microsoftsqlserver&logoColor=white" alt="SQL Server">
</p>

---

## Présentation du projet

**SmartTickets** est une plateforme web décisionnelle conçue pour accompagner le responsable support dans l'analyse, l'anticipation et le pilotage de la performance du service HelpDesk.

À partir des données de gestion des tickets, la plateforme fournit des indicateurs, des estimations prédictives et des outils de priorisation pour aider à repérer les situations nécessitant une attention particulière.

Le projet repose sur deux modules fonctionnels complémentaires :

- **ANTICIPATION :** consacré à l'identification des risques, à l'exploitation des résultats prédictifs et à la priorisation des tickets.
- **PILOTAGE :** consacré à l'analyse de la performance HelpDesk, à l'étude de la satisfaction client et à la synthèse décisionnelle.

Le **Rapport décisionnel intelligent** réunit les principaux résultats de ces deux modules dans une synthèse destinée au responsable support.

Le projet SmartTickets a été réalisé dans le cadre du Projet de Fin d'Année (PFA) à l'Institut Supérieur d'Informatique et de Multimédia de Sfax (ISIMS), en collaboration avec ITANIS, durant l'année universitaire 2025–2026.

## Modules

### Module 1 — ANTICIPATION | Khawla Yousfi

Le module ANTICIPATION aide à repérer les risques et les tickets nécessitant une attention prioritaire. Il comprend :

- **Tableau de bord ANTICIPATION :** vue des estimations de risque SLA et de satisfaction ainsi que des informations utiles à l'analyse des tickets.
- **Analyse du risque SLA :** suivi du risque estimé par ticket, des échéances dépassées et de la prévision statistique mensuelle du taux de dépassement.
- **Priorisation par TOPSIS :** classement multicritère des tickets pour faciliter l'identification des priorités.

### Module 2 — PILOTAGE | Khouloud Yousfi

Le module PILOTAGE est consacré au suivi de la performance HelpDesk, à l'analyse de la satisfaction et à la synthèse décisionnelle. Il comprend :

- **Tableau de bord PILOTAGE :** suivi des indicateurs de performance HelpDesk.
- **Analyse de la satisfaction :** consultation des notes historiques `Ticket.Note`, de la prévision statistique mensuelle et des estimations par ticket éligible.
- **Rapport décisionnel intelligent :** synthèse des indicateurs, estimations, priorités TOPSIS et recommandations, consultable à l'écran ou imprimable en PDF.

## Architecture

Le client React communique avec l'API ASP.NET Core. Celle-ci s'appuie sur les services métier, Entity Framework Core et SQL Server; les estimations prédictives sont fournies par ML.NET.

```mermaid
flowchart TD
  Api["SmartTickets.Api"] --> Core["SmartTickets.Core"]
  Api --> Infra["SmartTickets.Infrastructure"]
  Api --> Ml["SmartTickets.ML"]
  Infra --> Core
  Infra --> Ml
  Ml --> Core
  Tests["SmartTickets.Tests"] --> Api
  Tests --> Infra
  Tests --> Ml
  Tests --> Core
```

## Structure du projet

### Vue d'ensemble

```mermaid
flowchart LR
  Root["SmartTickets/"]
  Root --> Api["SmartTickets.Api/"]
  Root --> Core["SmartTickets.Core/"]
  Root --> Infra["SmartTickets.Infrastructure/"]
  Root --> Ml["SmartTickets.ML/"]
  Root --> Tests["SmartTickets.Tests/"]
  Root --> Client["smart-tickets-client/"]
  Client --> Components["src/components/"]
  Client --> Pages["src/pages/"]
  Client --> ClientTests["src/test/"]
```

### Arborescence détaillée

```text
SmartTickets/
├── SmartTickets.Api/                  # API ASP.NET Core et contrôleurs
├── SmartTickets.Core/                 # Entités, DTO et contrats métier
├── SmartTickets.Infrastructure/       # Services, accès SQL Server et migrations EF Core
├── SmartTickets.ML/                   # Prédictions, features et pipelines ML.NET
├── SmartTickets.Tests/                # Tests backend
├── smart-tickets-client/
│   ├── public/
│   ├── scripts/
│   └── src/
│       ├── api/
│       ├── components/
│       ├── pages/
│       ├── test/
│       └── types/
├── .config/                           # Manifeste des outils .NET
├── SmartTickets.sln
└── README.md
```

Les projets .NET sont réunis dans `SmartTickets.sln`.

### Flux de données et rapport décisionnel

Le client React échange avec l'API, qui accède aux données SQL Server et fournit les résultats analytiques et prédictifs. Le rapport décisionnel rassemble ces résultats et les priorités TOPSIS dans une vue consultable ou imprimable.

```mermaid
flowchart TD
  User["Responsable support"] --> Client["Client React"]
  Client -->|"requêtes HTTP authentifiées"| Api["API SmartTickets"]
  Api -->|"lecture des données"| Sql[("SQL Server configuré")]
  Api --> Analytics["Indicateurs analytiques"]
  Api --> Inference["Estimations ML"]
  Sql --> Topsis["Classement TOPSIS"]
  Inference --> Topsis
  Topsis --> Priorities["Liste des tickets priorisés"]
  Analytics --> Report["Rapport décisionnel"]
  Inference --> Report
  Priorities --> Report
  Report --> Client
  Client --> Print["Vue imprimable du rapport"]
  Print --> Pdf["Impression ou Enregistrer en PDF"]
```

## Accès au dépôt et clonage

Après avoir obtenu l'accès au dépôt :

```powershell
git clone https://github.com/KhouloudYousfi/SmartTickets.git
Set-Location .\SmartTickets
```

## Prérequis

- Git et .NET SDK 8; les projets ciblent `net8.0`.
- SQL Server accessible et une base dont le schéma a été préparé.
- Node.js compatible avec les dépendances verrouillées : `^20.19.0 || >=22.12.0`.
- npm fourni avec l'installation de Node.js.
- Technologies principales : ASP.NET Core 8, Entity Framework Core 8.0.33, ML.NET 3.0.1, React 19.2.7, Vite 8.3.5 et TypeScript 6.0.x.

## Installer les dépendances

Depuis la racine du dépôt :

```powershell
dotnet restore .\SmartTickets.sln
Push-Location .\smart-tickets-client
npm ci
Pop-Location
```

## Configurer le backend

L'API lit `ConnectionStrings:DefaultConnection` depuis la configuration ASP.NET Core. Les fichiers `appsettings*.json` sont chargés, les User Secrets sont utilisés en développement et les variables d'environnement prévalent sur ces sources. Hors de `Development`, fournissez la chaîne via l'environnement ou la configuration du déploiement. La chaîne doit préciser un serveur et une base SQL Server.

Depuis la racine du dépôt, configurez la chaîne de connexion dans les User Secrets de l'API en développement. L'exemple ci-dessous utilise l'authentification Windows intégrée :

```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=<SERVEUR_SQL>;Database=<BASE_AUTORISEE>;Integrated Security=True;Encrypt=True;TrustServerCertificate=False" --project .\SmartTickets.Api\SmartTickets.Api.csproj
```

Avec `Encrypt=True;TrustServerCertificate=False`, le certificat présenté par SQL Server doit être approuvé par le système et correspondre au nom du serveur utilisé dans la chaîne. Si le certificat de votre serveur local n'est pas approuvé, configurez un certificat et une chaîne de confiance adaptés; ne désactivez pas sa validation comme solution générale.

La clé de signature JWT est obligatoire, doit contenir au moins 32 octets UTF-8 et ne doit pas être faible ou contenir un placeholder. Depuis la racine du dépôt, générez une valeur aléatoire et stockez-la dans les User Secrets de développement :

```powershell
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$secretBytes = New-Object byte[] 48
try {
    $rng.GetBytes($secretBytes)
    $jwtSecret = [Convert]::ToBase64String($secretBytes)
    dotnet user-secrets set "Jwt:SecretKey" $jwtSecret --project .\SmartTickets.Api\SmartTickets.Api.csproj
}
finally {
    $rng.Dispose()
    Remove-Variable rng, secretBytes, jwtSecret -ErrorAction SilentlyContinue
}
```

`SMARTTICKETS_JWT_SECRET` est prioritaire lorsqu'elle est définie. En développement, `Jwt:SecretKey` dans les User Secrets est utilisée seulement si cette variable est absente ou vide; hors de `Development`, la variable d'environnement est la seule source acceptée. Ne placez pas de secrets dans les fichiers suivis par Git.

Paramètres d'environnement courants :

| Paramètre | Utilité |
| --- | --- |
| `ConnectionStrings__DefaultConnection` | Chaîne SQL Server; en développement, elle peut aussi être configurée dans les User Secrets de l'API. |
| `SMARTTICKETS_JWT_SECRET` | Clé JWT obligatoire hors développement; elle remplace la valeur User Secrets en développement. |
| `SMARTTICKETS_JWT_ISSUER`, `SMARTTICKETS_JWT_AUDIENCE` | Émetteur et audience JWT. |
| `SMARTTICKETS_JWT_ACCESS_MINUTES` | Durée du jeton d'accès, comprise entre 1 et 60 minutes. |
| `AllowedOrigins__0`, `AllowedOrigins__1`, … | Origines autorisées; hors développement, elles doivent être des origines HTTPS non locales. |
| `AzureAd__Enabled` | Active la connexion Microsoft Entra, désactivée par défaut. |
| `SMARTTICKETS_AZUREAD_CLIENT_ID`, `SMARTTICKETS_AZUREAD_TENANT_ID` | Identifiants nécessaires si la connexion Microsoft est activée. |

## Base de données

L'API utilise une base SQL Server dont le schéma doit être prêt avant le lancement. Elle n'applique pas automatiquement les migrations.

## Inscription et authentification

Le client propose les pages `/login` et `/register`. L'inscription exige l'acceptation des conditions, crée un compte local actif et ouvre une session. Les mots de passe sont protégés par BCrypt.

La connexion Microsoft Entra est optionnelle et désactivée par défaut. Un utilisateur connecté peut lier une identité Microsoft à son compte existant.

## Lancer l'API

La base doit être accessible et disposer du schéma requis avant d'utiliser les fonctionnalités qui interrogent SQL Server. Depuis la racine du dépôt :

```powershell
dotnet run --project .\SmartTickets.Api\SmartTickets.Api.csproj --launch-profile http
```

Le profil `http` démarre l'API sur `http://localhost:5177`. En développement, Swagger est disponible sur `http://localhost:5177/swagger`.

## Lancer le frontend

Depuis la racine du dépôt, dans un autre terminal :

```powershell
Set-Location .\smart-tickets-client
npm run dev
```

Vite indique l'adresse du client, généralement `http://localhost:5173`. Le client utilise `VITE_API_URL`; sa valeur par défaut est `http://localhost:5177/api`. Pour la remplacer en développement, créez `smart-tickets-client/.env.local` :

```dotenv
VITE_API_URL=http://localhost:5177/api
```

Les variables `VITE_*` sont intégrées au code client et ne doivent contenir aucun secret. Les deux applications doivent utiliser des origines autorisées par la configuration CORS de l'API.

## Tests

Pour lancer les tests .NET depuis la racine du dépôt :

```powershell
dotnet test .\SmartTickets.sln --configuration Release
```

La suite comprend des tests unitaires et des tests d'intégration. Certains tests SQL nécessitent une base de test dédiée configurée séparément.

Les tests du client peuvent être lancés depuis la racine du dépôt :

```powershell
npm test
```

Cette commande délègue à Vitest dans `smart-tickets-client`. Pour compiler ou analyser le client, exécutez les commandes depuis son dossier :

```powershell
Push-Location .\smart-tickets-client
npm run build
npm run lint
Pop-Location
```

La compilation utilise TypeScript et Vite; l'analyse statique utilise Oxlint.

## Fonctionnalités prédictives

SmartTickets intègre des modèles de prédiction qui enrichissent l'analyse des performances du support et permettent d'anticiper les situations nécessitant une attention particulière avant la clôture des tickets.

- **Prédiction de la satisfaction client :** estime la satisfaction finale d'un client à partir des informations disponibles sur un ticket en cours de traitement. Cette fonctionnalité permet d'identifier les risques d'insatisfaction et d'orienter les actions de suivi du responsable support.
- **Prédiction du risque de dépassement SLA :** évalue la probabilité qu'un ticket dépasse son délai de service contractuel. Elle permet d'anticiper les retards potentiels et de mieux prioriser les interventions avant l'échéance SLA.

Les résultats de ces prédictions sont intégrés aux tableaux de bord et au rapport décisionnel intelligent afin de fournir une vision complémentaire des performances du support et des risques opérationnels.

## Rapport décisionnel

Le rapport décisionnel intelligent rassemble les résultats utiles à l'analyse et à la prise de décision :

- **Indicateurs historiques :** activité, charge, catégories, durées de résolution et satisfaction enregistrée.
- **Résultats prédictifs :** estimations de satisfaction et de risque SLA pour les tickets éligibles.
- **Synthèse décisionnelle :** constats, recommandations de revue et plan d'action pour éclairer les décisions.

Le rapport peut être consulté dans l'application, imprimé ou enregistré en PDF depuis le navigateur. Les recommandations sont des suggestions de revue et ne déclenchent pas d'action corrective automatique.

### Priorisation par TOPSIS

TOPSIS compare les tickets selon plusieurs critères complémentaires, notamment leur priorité, leur ancienneté, le risque SLA, la satisfaction estimée, la durée estimée et le nombre de collaborateurs. Le résultat aide à identifier les tickets à traiter en priorité.

## Auteures

| Auteur | Contributions | GitHub |
| :--- | :--- | :--- |
| **Khawla Yousfi** | Module ANTICIPATION : tableau de bord, prédiction du risque SLA et priorisation TOPSIS. | [![GitHub](https://img.shields.io/badge/GitHub-KhawlaYousfi-181717?style=flat-square&logo=github)](https://github.com/KhawlaYousfi) |
| **Khouloud Yousfi** | Module PILOTAGE : tableau de bord, analyse de la satisfaction et rapport décisionnel intelligent. | [![GitHub](https://img.shields.io/badge/GitHub-KhouloudYousfi-181717?style=flat-square&logo=github)](https://github.com/KhouloudYousfi) |

---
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