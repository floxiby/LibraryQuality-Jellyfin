# Library Quality 1.0.1

Anciennement Metadata Manager et Tag Cleaner. Plugin natif pour Jellyfin Server 12.4.0 / .NET 10. Auteur : floxiby. Ne dépend pas de JavaScript Injector ; aucun accès SQL direct.

## Installation depuis le catalogue

Dans Jellyfin, ouvrir **Administration > Extensions > Dépôts**, ajouter le dépôt **Library Quality** avec cette URL :

```text
https://raw.githubusercontent.com/floxiby/LibraryQuality-Jellyfin/main/manifest.json
```

Actualiser le catalogue, installer Library Quality et redémarrer Jellyfin. Compatible avec Jellyfin Server 12.4.0 et .NET 10. Les binaires sont disponibles dans [Releases](https://github.com/floxiby/LibraryQuality-Jellyfin/releases).

[English overview](README.md)

## Mise à jour depuis Library Quality 0.6.0, 0.5.3, 0.5.2, 0.5.1, 0.5.0, Metadata Manager 0.4.1, 0.4.0, 0.3.0 ou Tag Cleaner, sur Windows

1. Dans la version installée, désactiver et enregistrer toutes les tâches planifiées. Sauvegarder la configuration et la base de données du serveur.
2. Arrêter Jellyfin (application ou service Windows).
3. Déplacer TOUS les anciens dossiers Tag Cleaner, Metadata Manager et Library Quality hors du répertoire des plugins. Ne pas supprimer `plugins/configurations/Jellyfin.Plugin.TagCleaner.xml` ni `DataPath/TagCleaner/backups`.
4. Créer le dossier `Library Quality_1.0.1.0` dans le dossier `plugins` du serveur (habituellement `C:\ProgramData\Jellyfin\Server\plugins` pour l'installation tray). Extraire le ZIP d'installation dedans. Les fichiers `Jellyfin.Plugin.LibraryQuality.dll` et `meta.json` doivent être directement dans ce dossier.
5. Redémarrer Jellyfin. Il ne doit rester qu'une entrée Library Quality dans Administration > Extensions. Fermer tout ancien onglet Tag Cleaner, ouvrir ses nouveaux paramètres et actualiser la page avec Ctrl+F5. Le titre doit afficher Library Quality 1.0.1.
6. Vérifier la liste blanche, le périmètre et les sauvegardes. Effectuer une simulation de chaque règle avant d'activer une tâche planifiée.

Le GUID et les chemins de sauvegarde sont conservés. Avant le redémarrage, serveur arrêté, copier `plugins/configurations/Jellyfin.Plugin.TagCleaner.xml` vers `plugins/configurations/Jellyfin.Plugin.LibraryQuality.xml` si le nouveau fichier n’existe pas. Conserver l’ancien XML comme sauvegarde. Le verrouillage des tags reste la règle générale par défaut lors de la migration ; tous les autres champs sont préservés. La page porte la version 1.0.1 ; la route API (`MetadataManager/admin/v040`) reste compatible avec la version précédente. Ne pas installer les deux versions ensemble. Le catalogue public est disponible via le manifest ci-dessous après la publication de la release.

## Interface

Cinq onglets : Qualité (ouverture par défaut), Tags (inventaire, liste blanche, fusions, renommage), Maintenance (sélection, simulation, exécution, planification et verrouillages), Sauvegardes, Paramètres (périmètre, contrôles qualité, rétention et configuration).
- Renommer modifie uniquement l’orthographe canonique d’un groupe (casse/espaces) ; les changements seront appliqués au nettoyage, après enregistrement. Pour changer le nom au-delà de la casse, utiliser Fusionner. Le bouton Médias ouvre un inventaire en lecture seule des contenus portant ce tag.
- Exécuter lance automatiquement le plan, puis demande une confirmation si des tags distincts disparaissent, si des fusions modifient les tags effectifs, ou si des champs autres que les tags changent. Normalisation de casse, dédoublonnage et ajout pur sans conflit n’exigent pas de confirmation supplémentaire. Annuler laisse le détail disponible. Le serveur recalcule et valide le jeton avant écriture ; deux lectures peuvent donc être nécessaires. Simulation manuelle toujours possible.
- Le serveur conserve la préservation des restrictions d'accès, sauvegarde préalable, journaux et restauration. Après un échec d'écriture, les écritures restantes sont arrêtées et comptées comme ignorées. Les tâches planifiées conservent leurs contrôles et sauvegardes sans confirmation interactive.

## Qualité des bibliothèques

Onglet **Qualité**, uniquement pour les administrateurs. Cliquer sur Analyser : le scan est manuel et ne modifie aucun média. Toutes les familles de médias et conteneurs prises en charge par le moteur historique sont couvertes (18 types). Les règles par défaut sont adaptées au type ; la vue générale sélectionne tous les types et bibliothèques. Une case mixte indique une règle active pour certains types seulement. Modifier une case applique uniquement ce changement aux types du périmètre choisi. Les profils spécifiques de bibliothèque restent prioritaires. Un profil de bibliothèque remplace celui du type, et les contrôles se cumulent pour les médias appartenant à plusieurs bibliothèques. Un profil vide exclut ce type dans la bibliothèque concernée. Les profils et exceptions sont persistants dans la configuration du plugin.

- Présence uniquement : affiche principale, logo, arrière-plan et miniature enregistrés dans Jellyfin. Pas de validation des fichiers physiques ni de résolution.
- Synopsis manquant : avertissement pour les saisons et épisodes, anomalie pour les films et séries. Le contrôle est ajouté au profil par défaut des saisons ; les profils personnalisés restent inchangés. Le dernier rapport est repondéré automatiquement ; relancer une analyse pour appliquer les nouveaux contrôles par défaut.
- Champs : titre, synopsis, date de sortie, genres, studios ; un identifiant non vide parmi TMDB, IMDb, TVDB, AniList et AniDB suffit.
- Contradictions : année de production différente de la date de sortie. Doublons : genres/studios répétitifs, identifiant externe partagé entre médias du même type, ou titre/année concordants dans une bibliothèque pour films/séries. Ce sont des signaux à vérifier, pas une preuve de doublon.
- Langue : détection locale heuristique du français sur le synopsis ; courts textes et résultats incertains sont distingués. Pas d'appel externe. Faux positifs/négatifs possibles.
- Score global = moyenne des contributions par média : 100 % sans anomalie ni avertissement actif, 90 % avec uniquement des avertissements, 0 % avec au moins une anomalie active. Seule la gravité maximale compte ; les compteurs d’anomalies et d’avertissements restent des nombres de constats. Les anomalies ignorées et suspicions (langue, dates contradictoires, doublons potentiels) n’affectent pas le score. Trois catégories sont visibles. Pas de score individuel. Aucun classement individuel.
- Filtrer le rapport par bibliothèque, type de média, date d'ajout, type d'anomalie, gravité, statut ignoré et titre. Filtres mémorisés dans le navigateur. Export CSV des résultats filtrés. Les anomalies peuvent être ignorées/réactivées individuellement ou en lot. Paramètres propose le nettoyage explicite des exceptions associées à des médias supprimés ; la fiche du média est accessible par lien dans un nouvel onglet.
- Seul le dernier rapport est conservé dans `DataPath/TagCleaner/quality-latest.json`. Il représente un instantané : relancer l'analyse après modifications. Aucun historique, tâche automatique, notification ou correction dans le nouvel audit.
- Les fonctionnalités de maintenance de la 0.4.1 restent inchangées. Les profils qualité/ignorés vivent dans le XML de configuration ; l’export complet (format 4) les inclut. Les anciens formats 1 à 3 restent importables et préservent les règles qualité existantes.

## Règles de maintenance indépendantes

L’onglet Maintenance rassemble les quatre règles, les boutons Simuler et Exécuter, le détail des plans et les réglages de planification. Enregistrer les modifications de configuration avant exécution.

### 1. Nettoyage des tags

Comportement conservé de Tag Cleaner : films, séries, épisodes et collections. Inventaire par type, recherche, tri par nom/fréquence, liste blanche lisible, fusions explicites. Le nettoyage manuel et planifié partagent le même périmètre enregistré (sélection de bibliothèques et types). La liste blanche reste globale.

Les comparaisons sont effectuées après suppression des espaces extérieurs, avec casse ignorée (OrdinalIgnoreCase .NET). Les accents différents ne sont pas assimilés. Les doublons sont supprimés. Une cible de fusion doit être autorisée ; une même source ne peut pas avoir plusieurs cibles ni être elle-même autorisée. Une liste blanche vide bloque le nettoyage.

L'inventaire de tags concerne ces quatre types, indépendamment du périmètre de nettoyage. Les trois autres règles ne sont pas limitées par ce périmètre.

### 2. Gestion des verrouillages

Toutes les bibliothèques. Médias et conteneurs pris en charge : films, séries, saisons, épisodes, collections, vidéos et trailers, musique (pistes, albums, artistes, clips), livres et livres audio, photos et albums photo, playlists et enregistrements présents dans la bibliothèque. Les personnes, genres, studios, années, dossiers système, chaînes/programmes du guide TV ne sont pas des médias à modifier et sont exclus.

La section Verrouillages avancés de Maintenance permet de choisir, pour chaque champ disponible dans l'API Jellyfin, « Verrouiller », « Déverrouiller » ou « Ne pas modifier ». Une règle générale s'applique à tous les types et chaque type peut la remplacer ou en hériter. Le défaut historique reste Tags = verrouiller, même si les tags sont vides ; tous les autres champs sont préservés. Les champs disponibles comprennent notamment le titre, le résumé, les genres, les studios, les tags, la classification et les acteurs.

Le verrouillage complet IsLocked n'est jamais modifié ; un média intégralement verrouillé est ignoré par cette règle, même si un déverrouillage est demandé. L'application ne change aucune valeur de métadonnée. La restauration ne touche que les champs modifiés par l'opération et préserve les verrouillages non concernés, y compris ceux apparus depuis. Les médias devenus intégralement verrouillés sont ignorés par cette restauration.

### 3. Studios des séries

Toutes les bibliothèques de séries. Pour chaque série :
- Si elle possède déjà des studios, les conserver exactement tels quels.
- Si elle n'en possède aucun, récupérer l'union des studios non vides des saisons et épisodes, sans doublons de casse et espaces extérieurs. Écrire la série en premier.
- Retirer les studios des saisons et épisodes uniquement si la série a été retrouvée et ses studios confirmés. Un échec du transfert ou une série introuvable laisse les studios des enfants en place.
- Les films et autres types restent inchangés. Les verrouillages existants (y compris verrouillage complet) restent identiques.

Les sauvegardes incluent les studios avant/après. La restauration restaure les enfants avant la série et conserve les studios transférés de la série si les enfants n'ont pas pu retrouver leurs studios originaux.

### 4. Propagation des tags des collections

Toutes les collections, sans restriction de bibliothèque de nettoyage. Chaque tag de collection correspondant à la liste blanche (ou à un alias explicite de tag autorisé) est ajouté sous son nom canonique aux médias appartenant à la collection. Les tags existants sont conservés ; un alias déjà présent est considéré comme équivalent et évite un doublon. Une collection imbriquée reçoit les tags et les transmet à ses contenus ; les collections multiples combinent les tags et les cycles sont détectés.

Les séries reçoivent les tags au niveau de la série seule, jamais sur leurs saisons et épisodes, même si ces derniers sont directement liés à la collection. Aucun tag n'est retiré lorsque la collection perd un tag ou un média. Le nettoyage des tags reste une règle distincte. La propagation exige une liste blanche non vide et ne modifie pas les studios ni les verrouillages.

## Exécution groupée

Les quatre cases à cocher sont directement visibles dans Maintenance. Une seule case cochée lance une simulation individuelle ; plusieurs cases lancent une simulation groupée. Aucune case cochée : la simulation est désactivée. Modifier la sélection invalide la simulation précédente. L'ordre est fixe : nettoyage des tags, studios des séries, propagation des tags, gestion des verrouillages. Le lot tient compte des modifications de tags prévues par le nettoyage avant de simuler la propagation.

Après validation, les règles sont exécutées successivement, en une seule opération, et non en parallèle sur les mêmes médias. Chaque règle possède son propre journal lorsque des modifications sont nécessaires. Les journaux du lot portent un identifiant commun. Une erreur d'écriture arrête les règles suivantes ; l'annulation conserve les modifications déjà effectuées et les journaux correspondants. Il n'y a pas de retour arrière automatique. Pour annuler les modifications d'un lot, désactiver les tâches et restaurer ses sauvegardes de la plus récente à la plus ancienne. Le résultat distingue les règles terminées, échouées et non exécutées. Les tâches planifiées individuelles restent indépendantes ; le lot est une action manuelle.

## Fusion des contrôles Audit et Qualité

L’ancien onglet Audit a été supprimé. Ses contrôles spécifiques sont intégrés dans Qualité : doublons de tags, tags hors liste blanche ou à normaliser dans le périmètre de maintenance, verrouillages non conformes, studios présents sur les saisons/épisodes et enfants orphelins. Les règles communes ne sont signalées qu'une fois. Les profils personnalisés 0.5.0 non vides héritent des contrôles de maintenance ajoutés ; les profils vides restent exclus. Relancer une analyse après mise à jour pour obtenir le rapport fusionné. L’ancien endpoint audit reste disponible pour la compatibilité technique.

## Planification

Quatre tâches natives dans Administration > Tâches planifiées, catégorie Maintenance. Les horaires initiaux des nouvelles tâches sont en heure locale serveur, modifiables depuis Jellyfin :

- Library Quality : Nettoyage des tags (03:00, clé historique TagCleanerCleanup ; le déclencheur existant est conservé).
- Library Quality : Gestion des verrouillages (03:15).
- Library Quality : Studios des séries (03:30).
- Library Quality : Tags des collections (03:45).

Les états d’activation sont conservés à la migration. Les tâches restent inactives tant que leurs cases ne sont pas activées et enregistrées. Toutes les opérations sont sérialisées au sein du plugin, et exécutent un plan frais. Les déclencheurs sont gérés par Jellyfin, pas par l'export JSON du plugin. Les tâches manuelles peuvent être lancées indépendamment de la planification. Pour restaurer une sauvegarde, désactiver toutes les tâches puis enregistrer.

## Simulation, sauvegardes et sécurité

- La nouvelle page n'affiche plus de barre de progression ni de pourcentage de traitement. Un seul message d'état apparaît, accompagné du bouton Annuler le traitement si une opération manuelle est en cours. Les traitements manuels continuent côté serveur si la page est fermée ; l'annulation est coopérative.
- Toutes les routes API nécessitent une session administrateur (RequiresElevation). L'interface utilise ApiClient.ajax. Le plugin bloque les modifications de présence de tags impliqués dans des règles AllowedTags/BlockedTags de Jellyfin, y compris durant une propagation. Il ne change aucune politique utilisateur.
- Une simulation ne modifie aucun média. Pour une application manuelle, le plan est recalculé et comparé au jeton de simulation ; les états des champs sont revérifiés avant chaque écriture. Les médias intégralement verrouillés peuvent recevoir des modifications de valeurs de tags/studios comme demandé, sans modification de leur verrouillage complet.
- Un journal JSON avant/après est écrit avant toute modification. Si sa création échoue, aucune modification n'a lieu. Les annulations ou échecs conservent les écritures effectuées dans le journal.
- La restauration ne remplace que les valeurs de champs encore conformes à l'état attendu après modification. Elle crée elle-même un journal. Un ancien journal de Tag Cleaner dépourvu de champ Field est interprété comme un changement Tags uniquement. Le format 3 conserve les studios et les changements de verrouillages champ par champ ; les formats 1 et 2 restent acceptés par import.
- Historique : exporter/importer les sauvegardes, restaurer, supprimer explicitement, configurer la rétention (0 = illimitée). La purge préserve le dernier instantané, les opérations interrompues/échouées, les imports et toutes les sauvegardes des lots (suppression explicite uniquement). L'export/import de configuration conserve les règles, liste blanche, périmètre, rétention et états de planification ; l'import désactive toutes les tâches par sécurité. Les horaires sont gérés par Jellyfin.
- Le tableau de bord affiche les dernières opérations, les quatre tâches, les données de l'inventaire historique et les sauvegardes. Les statistiques dépendent des sauvegardes conservées ; les prochaines échéances quotidiennes/hebdomadaires sont indicatives.
- Éviter les scans, actualisations des métadonnées et modifications de règles d'accès pendant un traitement. Le serveur et les autres plugins peuvent modifier la bibliothèque en parallèle. Les sauvegardes de métadonnées standard peuvent actualiser les horodatages et fichiers de métadonnées, selon la configuration Jellyfin.
- Les sauvegardes contiennent des titres, identifiants, tags et studios : ne pas les publier. Aucune modification directe de fichiers vidéo, ni suppression de médias.

## Compilation et tests

SDK .NET 10, dans le dossier source :
```powershell
dotnet restore
dotnet build -c Release
dotnet run --project tests/Integration.csproj -c Release
```
DLL : `bin/Release/net10.0/Jellyfin.Plugin.LibraryQuality.dll`.

Tests d'interface : `npm install jsdom playwright`, `npx playwright install chromium`, puis `node tests/dom-test.cjs` et `node tests/ui-test.cjs` (variable CHROMIUM_PATH facultative). Les services Jellyfin sont simulés, les API de compilation utilisent les vrais paquets 12.4.0. Voir VALIDATION.md.

## Validation réelle recommandée

- Vérifier le chargement de la nouvelle page, l'absence de barre de progression, la configuration héritée et les quatre tâches.
- Simuler chaque règle, en particulier le verrouillage sur un média avec des champs déjà verrouillés, une série sans studio et une collection avec tags autorisés/interdits.
- Exécuter un audit, vérifier les points signalés et le CSV. Simuler un lot contenant nettoyage et propagation, puis appliquer manuellement après vérification. Vérifier la persistance dans Jellyfin après redémarrage, puis restaurer les sauvegardes en ordre inverse.
- Contrôler que les tags/studios et verrouillages non concernés sont inchangés et que les règles d'accès sont toujours respectées. Vérifier les interactions avec Studio Collections.
- Activer les tâches indépendamment après validation.

## Développement

Les sources de l’interface sont dans `ui/`. Après modification, exécuter `node ui/build.cjs` puis `node ui/build.cjs --check`. Le fichier `config.html` généré est inclus pour compiler sans Node. Le moteur historique Audit est retiré ; Qualité est le seul moteur de contrôle. Les identifiants historiques de configuration, routes restantes et tâches restent inchangés.
