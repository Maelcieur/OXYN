#!/bin/bash
# Compile le payload avec devkitARM. Usage : build.sh [clean]
# La BDK de hekate est téléchargée dans ../third_party/hekate si absente, épinglée par le hash de commit
# (un tag peut être déplacé ; un hash non). HEKATE_VERSION n'est que l'étiquette lisible de ce commit.
HEKATE_VERSION=v6.5.4
HEKATE_COMMIT=45cd81ed08e30a26ba380958c7e20b55c342834b

export DEVKITPRO=/opt/devkitpro DEVKITARM=/opt/devkitpro/devkitARM
export PATH=/opt/devkitpro/devkitARM/bin:/opt/devkitpro/tools/bin:$PATH
cd "$(dirname "$0")" || exit 1

if [ ! -d ../third_party/hekate/bdk ]; then
	mkdir -p ../third_party/hekate || exit 1
	(
		cd ../third_party/hekate || exit 1
		git init -q . &&
		git remote add origin https://github.com/CTCaer/hekate.git &&
		git fetch -q --depth 1 origin "$HEKATE_COMMIT" &&
		git checkout -q FETCH_HEAD
	) || { echo "Échec du téléchargement de hekate ($HEKATE_VERSION, $HEKATE_COMMIT)."; rm -rf ../third_party/hekate; exit 1; }
fi

# Dépôt déjà présent : il doit être exactement sur le commit attendu.
actual=$(git -C ../third_party/hekate rev-parse HEAD 2>/dev/null)
if [ "$actual" != "$HEKATE_COMMIT" ]; then
	echo "third_party/hekate est sur $actual au lieu de $HEKATE_COMMIT ($HEKATE_VERSION) : supprimer le dossier pour le retélécharger."
	exit 1
fi

make -j8 "$@" 2>&1 | grep -vE "^CC |^AS "
exit ${PIPESTATUS[0]}
