<p align="center">
  <img src="smart-tickets-client/public/logo_smart_tickets.png" alt="SMART TICKETS Logo" width="200"/>
</p>
<p align="center">
  <strong>Plateforme Intelligente d'Analyse, de Prédiction et d'Aide à la Décision pour le Support</strong><br>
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

À partir des données issues de la gestion des tickets, la plateforme transforme les informations opérationnelles en indicateurs d'analyse, en résultats prédictifs et en éléments de priorisation. Elle permet ainsi de dépasser le simple suivi de l'activité passée pour apporter une vision complémentaire des situations à surveiller et des tickets nécessitant une attention particulière.

Le projet repose sur deux modules fonctionnels complémentaires :

- **ANTICIPATION :** consacré à l'identification des risques, à l'exploitation des résultats prédictifs et à la priorisation des tickets.
- **PILOTAGE :** consacré à l'analyse de la performance HelpDesk, à l'étude de la satisfaction client et à la synthèse décisionnelle.

Les deux modules s'appuient sur les données de la plateforme et sur des traitements analytiques et prédictifs adaptés à leurs objectifs. Le **Rapport décisionnel intelligent** complète cette organisation en réunissant les principaux résultats des deux modules dans une synthèse destinée à faciliter la compréhension de la situation et la prise de décision par le responsable support.

SmartTickets est développé en collaboration avec ITANIS et l'ISIMS de Sfax.

## Modules

### Module 1 — ANTICIPATION | Khawla Yousfi

Le module ANTICIPATION est consacré à l'identification prévisionnelle des risques et à la détermination des tickets nécessitant une attention prioritaire. Il regroupe les fonctionnalités suivantes :

- **Tableau de bord ANTICIPATION :** présentation des résultats des deux modèles de prédiction Machine Learning — risque de dépassement SLA et satisfaction client — ainsi que des informations nécessaires à l'analyse et à la priorisation des tickets.
- **Analyse du risque SLA :** la page SLA distingue le risque futur estimé par ticket, les échéances déjà dépassées et la prévision statistique mensuelle du taux de dépassement calculée à partir de l'historique.
- **Priorisation des tickets par TOPSIS :** classement multicritère des tickets à l'aide de la méthode TOPSIS, afin d'établir un ordre de priorité et de faciliter l'identification des tickets nécessitant une attention particulière.

### Module 2 — PILOTAGE | Khouloud Yousfi

Le module PILOTAGE est consacré au suivi de la performance HelpDesk, à l'estimation de la satisfaction client et à la restitution des résultats sous forme de rapport décisionnel. Il regroupe les fonctionnalités suivantes :

- **Tableau de bord PILOTAGE :** suivi et analyse des indicateurs de performance HelpDesk à partir des données disponibles.
- **Analyse de la satisfaction :** la page dédiée présente les notes historiques `Ticket.Note`, une prévision statistique mensuelle distincte du ML et les prédictions de satisfaction par ticket éligible avant sa clôture.
- **Rapport décisionnel intelligent :** consolidation des indicateurs de performance, des résultats prédictifs, des priorités issues de TOPSIS, des constats analytiques et des recommandations de revue dans un rapport structuré, conçu pour l’impression ou l’enregistrement au format PDF.

Le modèle Satisfaction est présenté dans le tableau de bord ANTICIPATION et dans la page Satisfaction de PILOTAGE; cette dernière associe aussi l'analyse historique et une prévision statistique mensuelle. La note prédite reste une valeur de régression continue entre 1 et 5. Son étiquette descriptive est `Insatisfait` sous 2,5, `Neutre` de 2,5 inclus à 3,5 exclu, et `Satisfait` à partir de 3,5. Ces étiquettes ne sont pas des probabilités calibrées. Il s'agit de deux vues de la même capacité du modèle, et non de deux modèles distincts. Le rapport décisionnel de PILOTAGE consolide les résultats des deux modules.

Les prédictions et les résultats de priorisation constituent des éléments d'aide à l'analyse. Ils sont destinés à éclairer le responsable support et ne remplacent pas son appréciation ni sa décision.


## Architecture

L'API ASP.NET Core expose les opérations utilisées par le client React. Elle assemble les services d'Infrastructure et de ML; Infrastructure utilise Entity Framework Core pour accéder à SQL Server. Le projet ML charge les artefacts versionnés pour effectuer l'inférence.

Les flèches entre projets .NET ci-dessous représentent leurs références de projet, pas seulement des échanges à l'exécution. Le projet de tests est référencé pour les tests et ne fait pas partie du flux d'exécution normal de l'application.

```mermaid
flowchart LR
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

## Structure du Projet

### Vue d'ensemble

```mermaid
flowchart TD
  Root["SmartTickets/"]
  Root --> Api["SmartTickets.Api/"]
  Root --> Core["SmartTickets.Core/"]
  Root --> Infra["SmartTickets.Infrastructure/"]
  Root --> Ml["SmartTickets.ML/"]
  Root --> Tests["SmartTickets.Tests/"]
  Root --> Models["Models/"]
  Root --> Client["smart-tickets-client/"]
  Models --> Sla["SlaRisk/"]
  Models --> Satisfaction["Satisfaction/"]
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
├── Models/
│   ├── SlaRisk/
│   │   ├── model.zip
│   │   └── metadata.json
│   └── Satisfaction/
│       ├── model.zip
│       └── metadata.json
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

Le responsable support accède aux fonctionnalités de SmartTickets à travers le client React, qui communique avec l'API ASP.NET Core. L'API récupère les données nécessaires depuis SQL Server et mobilise les services analytiques et les modèles ML.NET pour produire les résultats des deux modules.

ANTICIPATION présente les estimations par ticket des modèles SlaRisk et Satisfaction, la prévision statistique mensuelle SLA et les résultats du classement TOPSIS. PILOTAGE fournit les indicateurs de performance HelpDesk ainsi que l'analyse de satisfaction, qui distingue notes historiques, prévision statistique mensuelle et prédictions ML par ticket.

Ces résultats sont ensuite réunis dans le rapport décisionnel développé dans le cadre du module PILOTAGE. Le rapport consolide ainsi les indicateurs analytiques, les prédictions des modèles SlaRisk et Satisfaction et les résultats de priorisation TOPSIS, avant leur présentation dans une vue imprimable permettant l'impression ou l'enregistrement au format PDF.

```mermaid
flowchart LR
  User["Responsable support"] --> Client["Client React"]
  Client -->|"requêtes HTTP authentifiées"| Api["API SmartTickets"]
  Api -->|"lecture des données"| Sql[("SQL Server configuré")]
  Api --> Analytics["Indicateurs analytiques"]
  Api --> Inference["Inférence ML.NET"]
  Inference --> Models[("Modèles SlaRisk et Satisfaction")]
  Analytics --> Json["Réponse JSON du rapport"]
  Inference --> Json
  Json --> Client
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

Le dépôt ne fixe pas de version du moteur SQL Server.

## Installer les dépendances

Depuis la racine du dépôt :

```powershell
dotnet restore .\SmartTickets.sln
Push-Location .\smart-tickets-client
npm ci
Pop-Location
```

## Configurer le backend

L'API lit `ConnectionStrings:DefaultConnection` depuis la configuration ASP.NET Core. Les fichiers `appsettings*.json` sont chargés, les User Secrets ne le sont qu'en développement, et les variables d'environnement prévalent sur ces sources. Hors de `Development`, fournissez la chaîne via l'environnement ou un fournisseur de configuration du déploiement. La valeur suivie dans le dépôt est vide. L'API exige un serveur et une base SQL Server explicitement indiqués, sans fichier de base attaché.

Depuis la racine du dépôt, configurez la chaîne de connexion dans les User Secrets de l'API en développement. L'exemple ci-dessous utilise l'authentification Windows intégrée :

```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=<SERVEUR_SQL>;Database=<BASE_AUTORISEE>;Integrated Security=True;Encrypt=True;TrustServerCertificate=False" --project .\SmartTickets.Api\SmartTickets.Api.csproj
```

Avec `Encrypt=True;TrustServerCertificate=False`, le certificat présenté par SQL Server doit être approuvé par le système et correspondre au nom du serveur utilisé dans la chaîne. Si le certificat de votre serveur local n'est pas approuvé, configurez un certificat et une chaîne de confiance adaptés; ne désactivez pas sa validation comme solution générale. La fabrique distincte de connexion d'entraînement SlaRisk utilise `TrustServerCertificate=True` uniquement pour sa cible locale contrôlée, pas pour `DefaultConnection`.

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

La commande transforme 48 octets aléatoires en texte Base64; l'application utilise cette chaîne directement comme texte UTF-8 et ne la décode pas. La limite de 32 octets est donc vérifiée sur la chaîne utilisée comme secret, pas sur les octets aléatoires d'origine.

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

## Migrations et précautions SQL

Le manifeste `.config/dotnet-tools.json` ne fournit pas `dotnet-ef`. Installez le CLI globalement uniquement si vous devez gérer les migrations; la version 8.0.33 correspond aux versions EF Core du projet. Les commandes utilisent `AppDbContext` dans Infrastructure et l'API comme projet de démarrage :

```powershell
dotnet tool install --global dotnet-ef --version 8.0.33
dotnet ef migrations list --project .\SmartTickets.Infrastructure\SmartTickets.Infrastructure.csproj --startup-project .\SmartTickets.Api\SmartTickets.Api.csproj --context AppDbContext
```

`migrations list` permet d'examiner l'historique; le démarrage normal de l'API n'applique pas les migrations. `database update` est une opération explicite, pas une étape systématique du lancement. Avant de l'utiliser, examinez chaque migration en attente, vérifiez la base cible et son historique, obtenez l'autorisation du propriétaire et réalisez une sauvegarde adaptée.

```powershell
dotnet ef database update --project .\SmartTickets.Infrastructure\SmartTickets.Infrastructure.csproj --startup-project .\SmartTickets.Api\SmartTickets.Api.csproj --context AppDbContext
```

La source utilisée pour entraîner SlaRisk est distincte de `DefaultConnection` et limitée à une cible locale; l'entraînement n'est pas requis pour l'inférence normale avec les modèles fournis. N'activez pas l'entraînement sans vérifier sa cible et obtenir l'autorisation du propriétaire des données.

## Inscription et authentification

Le client expose les routes `/login` et `/register`. Le formulaire d'inscription recueille le nom, le prénom, l'adresse e-mail, le mot de passe et sa confirmation; l'acceptation explicite des conditions est obligatoire. L'API `POST /api/auth/register` exige `termsAccepted: true`, crée un compte local actif et ouvre immédiatement une session. Le client connecte ensuite l'utilisateur sans étape de connexion séparée. Les mots de passe sont hachés avec BCrypt; l'inscription et la connexion locales utilisent les adresses e-mail normalisées. `IsEmailVerified` indique uniquement si le compte a été lié à une identité Microsoft; il ne conditionne pas l'accès.

Le mot de passe doit comporter au moins 8 caractères et respecter la limite de 72 octets de BCrypt. Les champs nom et prénom sont limités à 200 caractères et l'e-mail à 200 caractères.

Microsoft Entra est désactivée par défaut. Le client configure MSAL avec `VITE_AZURE_LOGIN_ENABLED`, `VITE_AZURE_CLIENT_ID` et `VITE_AZURE_TENANT_ID`. La connexion Microsoft utilise l'identité stable tenant/OID d'un compte existant déjà lié; elle ne crée pas de compte et ne lie pas automatiquement une adresse e-mail.

Un utilisateur connecté localement peut lier son identité Microsoft en fournissant son mot de passe local actuel et un ID token Microsoft valide. Les adresses e-mail locale et Microsoft n'ont pas besoin de correspondre. La liaison conserve le mot de passe local; ensuite, le compte peut continuer à se connecter avec celui-ci ou avec l'identité Microsoft liée.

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

Depuis la racine du dépôt, les tests .NET peuvent être lancés avec :

```powershell
dotnet test .\SmartTickets.sln --configuration Release
```

La suite xUnit comprend des tests unitaires/API et des tests utilisant EF Core InMemory. Les tests dépendant des artefacts ML canoniques sont ignorés si les paires de modèles et métadonnées requises sont absentes.

Les quatre tests d'intégration SQL qui écrivent des données sont ignorés si `SMARTTICKETS_TEST_SQLSERVER` n'est pas défini. Ils exigent la base dédiée `SmartTickets_RefreshTokenTests` et ne doivent jamais viser `db_helpdesk`, une base partagée ou de production.

Le test `CanonicalCurrentStateSqlServerPath_ReproducesValidatedDatasetInvariants` vérifie l'identité de la source SQL locale et les invariants de l'ensemble d'entraînement SlaRisk chargé depuis cette source. Il est ignoré sauf si `SMARTTICKETS_RUN_LOCALHOST_READONLY_SQL_INTEGRATION=1`; sa cible attendue est `localhost/db_helpdesk`. Ne l'activez qu'avec l'approbation du propriétaire et une identité SQL disposant uniquement des droits SELECT nécessaires. `ApplicationIntent.ReadOnly` ne limite pas les permissions SQL et ne garantit pas, à lui seul, l'absence d'écriture.

Depuis `smart-tickets-client` :

```powershell
npm test
npm run build
npm run lint
```

Ces commandes lancent respectivement Vitest, la compilation TypeScript et Vite, puis Oxlint. Cette documentation décrit les commandes disponibles; elle ne constitue pas un résultat d'exécution ou de validation.

## Modèles ML.NET

```mermaid
flowchart TD
  source["SQL Server<br/>Tickets et données client, agent, intervention, collaborateurs"] --> satOpen
  source --> slaOpen

  satArtifact["Artefact Satisfaction versionné<br/>chargé et vérifié au démarrage"] --> satInfer
  slaArtifact["Artefact SlaRisk versionné<br/>chargé et vérifié au démarrage"] --> slaInfer

  subgraph SAT["Satisfaction — PILOTAGE"]
    direction TB
    satOpen["Ticket ouvert, disponible à la date d'analyse"]
    satData["Features : ticket, métriques agent et historiques client, agent, catégorie"]
    satPrep["Transformations numériques et encodage catégoriel ML.NET"]
    satInfer["Inférence de régression ML.NET"]
    satResult["Note estimée bornée à 1–5 et niveau"]
    satUse["Page Satisfaction PILOTAGE, tableau ANTICIPATION et rapport décisionnel"]
    satOpen --> satData --> satPrep --> satInfer --> satResult --> satUse
  end

  subgraph SLA["SlaRisk — ANTICIPATION"]
    direction TB
    slaOpen["Ticket ouvert à la date de référence"]
    slaThreshold{"Seuil SLA présent et strictement positif ?"}
    slaNoThreshold["Prédiction indisponible<br/>seuil absent ou invalide"]
    slaCheck{"Échéance SLA déjà dépassée ?"}
    slaOverdue["ALREADY_OVERDUE<br/>sans probabilité future"]
    slaDomain{"SLA compris entre 4 et 70 heures inclus ?"}
    slaOutOfDomain["OUT_OF_DOMAIN<br/>sans probabilité de risque futur"]
    slaData["Features : ticket, métriques agent et collaborateurs"]
    slaPrep["Âge, délai restant, ratio SLA et variables temporelles"]
    slaContract{"Données d'entrée et contrat du modèle valides ?"}
    slaInfer["Inférence de classification binaire ML.NET"]
    slaResult["Probabilité et niveau de risque SLA"]
    slaUnavailable["Prédiction invalide ou indisponible<br/>aucun score de remplacement"]
    slaUse["Tableau ANTICIPATION, rapport et TOPSIS si éligible"]
    slaOpen --> slaThreshold
    slaThreshold -- Non --> slaNoThreshold --> slaUse
    slaThreshold -- Oui --> slaCheck
    slaCheck -- Oui --> slaOverdue --> slaUse
    slaCheck -- Non --> slaDomain
    slaDomain -- Non --> slaOutOfDomain --> slaUse
    slaDomain -- Oui --> slaData --> slaPrep --> slaContract
    slaContract -- Non --> slaUnavailable --> slaUse
    slaContract -- Oui --> slaInfer --> slaResult --> slaUse
  end
```

Les artefacts canoniques chargés par l'application sont :

- `Models/SlaRisk/model.zip` avec `Models/SlaRisk/metadata.json`;
- `Models/Satisfaction/model.zip` avec `Models/Satisfaction/metadata.json`.

SmartTickets intègre deux modèles ML.NET versionnés, utilisés pour réaliser les prédictions des modules ANTICIPATION et PILOTAGE :

- **SlaRisk :** modèle de classification binaire qui estime le risque de dépassement du SLA associé à un ticket. Il contribue au module ANTICIPATION en fournissant une indication prédictive sur les tickets susceptibles de dépasser leur délai de service.
- **Satisfaction :** modèle de régression qui estime une note de satisfaction client avant la clôture du ticket. Cette estimation est présentée dans le tableau de bord ANTICIPATION et la page Satisfaction de PILOTAGE; elle reste distincte de l'historique `Ticket.Note` et de la prévision statistique mensuelle.

Chaque modèle est accompagné de ses métadonnées. Au chargement, le runtime vérifie la compatibilité de l'artefact avec les métadonnées et le contrat de features attendu.

L'entraînement automatique est désactivé par défaut ; les artefacts de modèles versionnés sont utilisés pour l'inférence. Leurs prédictions sont des estimations et doivent être interprétées en tenant compte des données disponibles et du contexte métier.

Pour l'inférence SlaRisk, un ticket ouvert avec un SLA futur compris entre 4 et 70 heures inclus peut être évalué. Un SLA absent, nul ou négatif ne produit pas de probabilité; si l'échéance est déjà dépassée, le statut `ALREADY_OVERDUE` est renvoyé sans probabilité future. Pour un ticket non dépassé dont le SLA est hors du domaine 4–70 heures, le service renvoie `OUT_OF_DOMAIN` sans score de risque futur. Le code d'entraînement sélectionne des tickets clôturés avec SLA positif et construit des observations aux landmarks de 10 % à 90 % du SLA, avant l'échéance; il n'applique pas de filtre 4–70 heures. Cela ne prouve toutefois pas la validité statistique du modèle pour toute durée : l'artefact ne publie pas la distribution observée des durées SLA.

Les métadonnées SlaRisk décrivent une évaluation de développement par validation croisée OOF (`OOF_CROSS_VALIDATED_DEVELOPMENT_EVALUATED`), mais indiquent `ModelQualityGateStatus=NOT_ASSESSED`, `FinalTestStatus=NOT_RUN_BY_OWNER_DECISION`, `ProductionPromotionStatus=NOT_REQUESTED` et `CertificationStatus=NOT_CERTIFIED`. La présence physique de l'artefact et la vérification de son contrat ne valent donc ni validation hors domaine observé ni certification de production.



## Rapport décisionnel

```mermaid
flowchart TD
  subgraph SOURCES["Sources de données"]
    historical["SQL Server<br/>Tickets historiques, SLA observés, notes Ticket.Note enregistrées, activité et charge"]
    current["SQL Server<br/>Tickets ouverts et données associées"]
  end

  historical --> histQuery["Collecte et agrégations historiques"]
  current --> predictive["Prédictions SLA et satisfaction sur les tickets éligibles"]
  predictive --> snapshots["Résultats prédictifs par ticket"]
  current --> rankingPopulation["Population ouverte pour TOPSIS"]
  snapshots --> topsisCheck{"Snapshots complets, valides,<br/>même date de référence et mêmes générations ?"}
  rankingPopulation --> topsisCheck
  topsisCheck -- Oui --> topsisReuse["Réutilisation des snapshots<br/>pour toute la population"]
  topsisCheck -- Non --> topsisFallback["Prédictions directes SLA et satisfaction<br/>pour toute la population"]

  histQuery --> assemble["Assemblage des indicateurs, prédictions et résultats TOPSIS"]
  snapshots --> assemble
  topsisReuse --> assemble
  topsisFallback --> assemble
  assemble --> findings["Findings<br/>Constats issus des règles et des analyses admissibles"]
  assemble --> insights["Insights et alertes"]
  insights --> findings
  findings --> recommendations["Recommendations<br/>Conditions, politiques et textes définis dans l'application"]
  findings --> actionPlan["ActionPlan<br/>Étapes de revue humaine"]
  recommendations --> actionPlan
  assemble --> reportDto["DTO du rapport"]
  findings --> reportDto
  recommendations --> reportDto
  actionPlan --> reportDto
  reportDto --> reportApi["GET /api/report<br/>JSON"]

  reportApi --> reactReport["Rapport React<br/>RapportPdf.tsx"]
  riskApi["GET /api/report/risk-tickets<br/>Pages SLA séparées"] --> reactReport
  reactReport --> printView["ReportPrintView.tsx<br/>Vue imprimable"]
  printView --> browserPrint["window.print()<br/>Impression ou PDF via le navigateur"]

  playwright["Playwright facultatif<br/>État de navigateur authentifié"] --> playwrightPage["Ouvre le rapport et prépare sa vue imprimable"]
  playwrightPage --> playwrightPdf["page.pdf()<br/>Export PDF automatisé"]
```

Le rapport décisionnel intelligent offre une synthèse des résultats issus des modules ANTICIPATION et PILOTAGE.

Le rapport met en perspective plusieurs dimensions complémentaires :

- **Résultats analytiques historiques :** indicateurs d’activité et de charge, répartition des catégories, durées de résolution, respect des SLA observé et notes `Ticket.Note` valides (1–5). Les données du projet peuvent être synthétiques; leur authenticité comme avis client n'est pas établie.
- **Résultats prédictifs et priorisation :** estimation du risque SLA et de la satisfaction pour les tickets ouverts éligibles, ainsi que le classement multicritère des tickets par TOPSIS lorsque les données nécessaires sont disponibles.

- **Synthèse décisionnelle :** Le rapport présente également les **Findings**, qui correspondent aux constats issus de l’analyse, les **Recommendations**, qui proposent des points de revue lorsque certaines conditions sont réunies, et l’**ActionPlan**, qui organise les étapes de revue humaine associées à certains constats.

Les indicateurs historiques et les prédictions portent sur des populations différentes. La cohorte historique est filtrée par date de création (`DateCreation`); ses séries d’activité regroupent les créations et clôtures de cette cohorte dans la période d’événement, tandis que les séries mensuelles de résolution et de SLA regroupent les clôtures de la cohorte selon leur date réelle et peuvent donc dépasser la période de création. La période par défaut couvre les trois derniers mois calendaires complets dans le fuseau demandé; le client transmet `Africa/Tunis` par défaut. `From` est inclusif et `To` comprend toute la journée locale, convertie en borne technique exclusive au début du jour suivant. Une borne absente reste ouverte et une période inversée est rejetée. Les prédictions ML par ticket portent sur les tickets ouverts éligibles à la date de référence. Les prévisions statistiques mensuelles des tableaux de bord sont calculées séparément à partir de séries historiques et ne sont ni des observations ni des prédictions ML individuelles. Pour SlaRisk, les tickets sans seuil SLA strictement positif, hors domaine 4–70 heures lorsqu'ils ne sont pas déjà dépassés, ou dont l'échéance est déjà dépassée ne reçoivent pas de probabilité de dépassement futur; les dépassements déjà constatés sont comptés séparément. Ces résultats ne doivent pas être interprétés comme des mesures portant nécessairement sur les mêmes tickets.

`GET /api/report` fournit les indicateurs, les prédictions et TOPSIS au format JSON, ainsi que la première page du tableau des tickets à risque. Il retourne aussi un `reportRunId` associé à cette génération. `GET /api/report/risk-tickets` utilise cet identifiant pour servir les pages suivantes et celles de l'impression depuis le même contexte prédictif, sans relancer les prédictions. Le contexte est conservé dans le cache mémoire du processus pendant 30 minutes; une page demandée sans identifiant ou après expiration reçoit une erreur explicite et nécessite de recharger le rapport. Avec plusieurs instances API sans cache partagé, une requête dirigée vers une autre instance peut également nécessiter ce rechargement. Le client React assemble ensuite la vue imprimable et appelle `window.print()` pour permettre l'impression ou l'enregistrement en PDF depuis le navigateur.

Un export automatisé facultatif est disponible avec Playwright. Il nécessite un état de navigateur déjà authentifié; ce fichier contient des données de session sensibles et ne doit pas être ajouté à Git :

Depuis le dossier `smart-tickets-client` :

```powershell
npm run report:pdf -- --storage-state "<ETAT_PLAYWRIGHT_AUTHENTIFIE.json>" --output "<RAPPORT.pdf>"
```

### Génération des recommandations

Les recommandations sont produites à partir de certains constats suffisamment documentés et répondant à des seuils définis dans l’application. Leur formulation repose sur des textes prédéfinis sélectionnés selon le type et l’état du constat, tandis que les valeurs chiffrées et les éléments de preuve sont issus des données du rapport.

Ce mécanisme déterministe adapte l’éligibilité des recommandations et les informations qui les accompagnent aux résultats disponibles. Les recommandations constituent des suggestions de revue destinées au responsable support ; elles ne déclenchent aucune action corrective automatiquement.
Tous les constats ne donnent pas lieu à une recommandation. Certains sont présentés uniquement comme des informations analytiques ou prédictives.

### Priorisation des tickets par TOPSIS

```mermaid
flowchart TD
  tickets["Tickets ouverts dans le périmètre du rapport"] --> sourceCheck
  snapshots["Snapshots prédictifs du rapport"] --> sourceCheck
  tickets --> sourceCheck{"Snapshots complets et valides<br/>pour toute la population, même date et générations cohérentes ?"}
  sourceCheck -- Oui --> reuse["Réutilisation des snapshots pour toute la population"]
  sourceCheck -- Non --> direct["Prédictions directes SLA et satisfaction<br/>pour toute la population"]
  reuse --> predictions["Évaluations SLA et satisfaction"]
  direct --> predictions
  predictions --> eligibility{"Évaluations requises valides<br/>ET durée estimée disponible<br/>ET (risque SLA valide<br/>OU dépassement observé) ?"}
  eligibility -- Non --> excluded["Ticket exclu du classement<br/>motif transmis; durée indisponible visible séparément"]
  eligibility -- Oui --> criteria["Vecteur de critères par ticket<br/>Priorité · ancienneté · probabilité SLA (ou score 1 pour dépassement constaté) · satisfaction prédite · durée métier Intervention.DureeEstimeeMinutes · collaborateurs"]
  criteria --> weights["Poids configurés et validés<br/>Somme égale à 1"]
  weights --> normalize["Normalisation des critères<br/>Puis pondération"]
  normalize --> ideals["Solutions idéales positive et négative<br/>Selon critères à maximiser ou minimiser"]
  ideals --> distances["Distances euclidiennes aux deux solutions"]
  distances --> coefficient["Coefficient de proximité<br/>Distance négative / somme des distances"]
  coefficient --> ranking["Tri décroissant et rang par ticket"]
  ranking --> report["Résultats TOPSIS intégrés au rapport"]
```

Les six critères appliqués, leurs poids et leurs directions sont :

| Critère | Poids | Direction |
|---|---:|---|
| Priority | 0.20 | Benefit |
| Age | 0.15 | Benefit |
| SLA risk | 0.35 | Benefit |
| Satisfaction | 0.20 | Cost |
| Estimated duration | 0.05 | Cost |
| Number of collaborators | 0.05 | Cost |
| **Total** | **1.00** | |

La durée estimée provient de `Intervention.DureeEstimeeMinutes`. Une durée estimée absente ou négative exclut le ticket du classement; une durée égale à zéro reste valide si une intervention existe. Les collaborateurs sont comptés distinctement par `AgentId`; l'absence de collaborateur conserve la valeur zéro. `ALREADY_OVERDUE` avec un score SLA de 1 représente un dépassement déjà observé, et non un risque futur prédit. Les égalités du coefficient TOPSIS sont départagées par `TicketId` croissant.

Les snapshots ne sont réutilisés que s'ils couvrent intégralement la population TOPSIS, contiennent des évaluations valides pour la même date de référence et proviennent d'une génération cohérente de chaque modèle requis. À défaut, TOPSIS recalcule les prédictions directement pour toute la population, sans mélanger snapshots et calculs directs. Une prédiction requise qui reste absente ou invalide est signalée et le ticket n'est pas classé. La population évaluée, les tickets éligibles et les motifs d'exclusion sont exposés séparément dans les réponses et le rapport.

## Auteures

| Auteur | Contributions | GitHub |
| :--- | :--- | :--- |
| **Khawla Yousfi** | Modules ANTICIPATION : Tableau de bord ANTICIPATION, prédiction du risque SLA et priorisation des tickets par TOPSIS. | [![GitHub](https://img.shields.io/badge/GitHub-KhawlaYousfi-181717?style=flat-square&logo=github)](https://github.com/KhawlaYousfi) |
| **Khouloud Yousfi** | Modules PILOTAGE : Tableau de bord PILOTAGE, prédiction de la satisfaction client et rapport décisionnel intelligent. | [![GitHub](https://img.shields.io/badge/GitHub-KhouloudYousfi-181717?style=flat-square&logo=github)](https://github.com/KhouloudYousfi) |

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