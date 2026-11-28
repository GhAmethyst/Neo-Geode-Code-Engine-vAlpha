# Geode IDE

Les fichiers `.ge`, `.gem` et `.kr` peuvent être associés à l’exécutable Geode IDE : un double-clic ouvre directement leur contenu dans un nouvel onglet nommé avec le fichier. Le nom du fichier actif est également affiché dans la barre de titre Windows. L’icône `GeodeLogo.ico`, issue du nouveau logo Geode, est intégrée à l’application et utilisée pour ces types de fichiers. Windows peut nécessiter un rafraîchissement de son cache d’icônes après l’installation.

Au démarrage, l’IDE affiche une page d’accueil avec trois actions : **Ouvrir**, **Nouveau** et **Paramètres**. **Nouveau** ouvre une fenêtre de choix entre Solution (`.ge`), Module (`.gem`) et Script (`.kr`). Les paramètres permettent de choisir la langue (français ou anglais) et le thème (clair, sombre ou Dracula) ; ces préférences sont enregistrées pour les prochains démarrages. Aucun fichier vide n’est ouvert automatiquement.

Geode IDE exécute les fichiers `.ge` avec son interpréteur intégré. Il réutilise les variables typées (`str`, `int`, `dec`, `bool`), les opérateurs arithmétiques et logiques, les conditions, les boucles, les fonctions et la console de l’IDE.

## Bibliothèque standard

Geode Standard Library est une application console séparée située dans `GeodeStandardLibrary`. Le bouton **Bibliothèque** de l’IDE ouvre sa fenêtre de console, qui affiche l’auteur, le copyright et la licence MIT. Dans cette console, utilisez `help()` pour lister les fonctions, `help(sqrt)` pour afficher l’aide d’une fonction ou `exit` pour fermer. L’IDE utilise directement le même projet pour évaluer les appels de la bibliothèque dans le code Geode.

Les expressions numériques peuvent utiliser `abs(x)`, `sqrt(x)`, `floor(x)`, `ceil(x)`, `round(x[, decimales])`, `min(x, ...)`, `max(x, ...)`, `pow(base, exposant)`, `sin(x)`, `cos(x)`, `tan(x)`, `log(x[, base])` et `exp(x)`. `help()` liste aussi les instructions Geode de base et `help(nom)` donne l’aide détaillée. Les constantes disponibles sont `pi`, `e`, `tau` (2π), `phi` (nombre d’or) et `nan` (valeur IEEE 754 « Not a Number »).

L’aide couvre les déclarations `str`, `int`, `dec`, `bool`, les conditions `if`/`elif`/`else`, les boucles `loop`, les fonctions `func`/`return`, l’affichage `write(...)`, l’import `Module.nom.gem` et le démarrage `Start.Sol(OS)`. `read([invite])` affiche une invite facultative, demande une chaîne à l’utilisateur et renvoie sa réponse, par exemple `str nom = read("Ton nom ?")`.

## Modules `.gem`

Placez un fichier module à côté du fichier `.ge`, importez-le avec `Module.math.gem`, puis appelez ses fonctions avec `math.nomFonction(...)`. Exemple de fonction dans `math.gem` :

```ge
func addition(a, b) {
    return a + b
}
```

Dans le fichier `.ge` :

```ge
Module.math.gem
int total = math.addition(2, 3)
write(total)
Start.Sol("Windows")
```

`Start.Sol` prend le système d’exploitation cible. Pour compiler une solution `.ge` ou un fichier `.kr`, utilisez le bouton « Compiler » : choisissez le dossier de destination de l’exécutable et cochez, si besoin, **Copier aussi le fichier source Geode dans ce dossier**. Les modules `.gem` importés sont copiés automatiquement. Le dossier choisi ne reçoit que l’exécutable et les fichiers Geode nécessaires ; les fichiers C# et intermédiaires de compilation sont créés temporairement puis supprimés. Par défaut, l’IDE propose `Build/<nom de la solution>/Output` à côté de la solution. L’exécutable Windows est autonome. Cette version de l’IDE prend en charge les solutions Windows et exécute le code avec l’interpréteur Geode intégré.

## Scripts `.kr`

Les fichiers `.kr` exécutent les mêmes instructions et fonctions Geode que les solutions `.ge` : types `str`, `int`, `dec`, `bool`, conditions, boucles, fonctions, modules `.gem`, `write` et `read`. `Start.Sol` reste réservé aux solutions `.ge` et ne peut pas être appelé depuis un `.kr`. **Exécuter** ou F5 interprète le fichier puis ouvre le résultat de `write(...)` dans le navigateur par défaut ; `read(...)` demande la saisie dans l’IDE.