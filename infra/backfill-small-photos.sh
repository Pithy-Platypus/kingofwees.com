#!/usr/bin/env bash
# Makes the small size (192 px, for the 48-pixel pictures beside entries) for every photo stored without one: photos
# posted before 2026-12-11's deploy, or from a page loaded before it. Reads each photo's thumbnail from Blob storage,
# shrinks it with sips (macOS), drops what JpegMetadata.Strip drops (APP1–APP15 and comments; sips writes an EXIF block)
# and uploads it as <id>-small.jpg. Safe to rerun: a photo that has a small file is left alone, nothing is overwritten.
# Usage: infra/backfill-small-photos.sh   (az login as an Owner of the resource group)
#
# Shared keys are off and only the app may write to the container, so the script gives the signed-in user
# Storage Blob Data Contributor on the photos container. It stays: the account's delete lock (provision.sh) refuses
# the removal of anything under it, a role assignment included. The script's last lines say how to take it away.
# The app remembers "no small file" for a photo it has served until it restarts: run this before a deploy, or restart
# the app's revision after it.
set -euo pipefail

SUBSCRIPTION="Playground"
GROUP="kingofwees.com"
PHOTOS_STORAGE="kingofweesphotos"
PHOTOS="photos"
ROLE="Storage Blob Data Contributor"
SMALL_EDGE=192       # SMALL_EDGE in source/frontend/src/king/photo.ts
MAX_SMALL_BYTES=30720 # PhotoRules.MaxSmallBytes

az account set --subscription "$SUBSCRIPTION"
ME=$(az ad signed-in-user show --query id -o tsv)
ACCOUNT=$(az storage account show -g "$GROUP" -n "$PHOTOS_STORAGE" --query id -o tsv)
SCOPE="$ACCOUNT/blobServices/default/containers/$PHOTOS"
blob() { local action=$1; shift; az storage blob "$action" --auth-mode login --account-name "$PHOTOS_STORAGE" -c "$PHOTOS" "$@"; }

WORK=$(mktemp -d); trap 'rm -rf "$WORK"' EXIT

if [[ -z "$(az role assignment list --assignee "$ME" --role "$ROLE" --scope "$SCOPE" --query "[0].id" -o tsv)" ]]; then
  echo "== Write access to $PHOTOS_STORAGE/$PHOTOS for the signed-in user"
  az role assignment create --assignee-object-id "$ME" --assignee-principal-type User --role "$ROLE" --scope "$SCOPE" -o none
fi

echo "== Listing the files (a new role can take up to ten minutes to count; a dot is a refusal, tried again)"
for attempt in {1..60}; do
  blob list --num-results '*' --query "[].name" -o tsv > "$WORK/names" 2>"$WORK/error" && break
  [[ $attempt -lt 60 ]] || { cat "$WORK/error" >&2; exit 1; }
  printf .; sleep 10
done

made=0; kept=0
while read -r thumb <&3; do
  id=${thumb%-thumb.jpg}
  if grep -qxF "$id-small.jpg" "$WORK/names"; then kept=$((kept + 1)); continue; fi
  blob download -n "$thumb" -f "$WORK/thumb.jpg" --no-progress -o none
  sips -Z "$SMALL_EDGE" -s format jpeg -s formatOptions 70 "$WORK/thumb.jpg" --out "$WORK/sips.jpg" >/dev/null
  python3 -I - "$WORK/sips.jpg" "$WORK/small.jpg" <<'STRIP'
import sys
jpeg = open(sys.argv[1], "rb").read()
assert jpeg[:2] == b"\xff\xd8", "not a JPEG"
kept, at = [jpeg[:2]], 2
while True:
    assert jpeg[at] == 0xFF, "not a JPEG segment"
    code, length = jpeg[at + 1], int.from_bytes(jpeg[at + 2:at + 4], "big")
    if code == 0xDA:  # the scan: everything from here on is the picture
        kept.append(jpeg[at:])
        break
    if not (0xE1 <= code <= 0xEF or code == 0xFE):
        kept.append(jpeg[at:at + 2 + length])
    at += 2 + length
open(sys.argv[2], "wb").write(b"".join(kept))
STRIP
  bytes=$(wc -c < "$WORK/small.jpg" | tr -d ' ')
  [[ $bytes -le $MAX_SMALL_BYTES ]] || { echo "$id: $bytes bytes is over the limit; left without a small file" >&2; continue; }
  blob upload -n "$id-small.jpg" -f "$WORK/small.jpg" --content-type image/jpeg --overwrite false --no-progress -o none
  made=$((made + 1)); echo "$id: $bytes bytes"
done 3< <(grep -- '-thumb\.jpg$' "$WORK/names" || true)

echo "== Done: $made made, $kept already had one."
echo "   Your write access to the photos stays. To take it away (the lock has to come off for it, then go back on):"
echo "   az lock delete -n do-not-delete --resource $ACCOUNT"
echo "   az role assignment delete --assignee $ME --role \"$ROLE\" --scope $SCOPE"
echo "   az lock create -n do-not-delete --lock-type CanNotDelete --resource $ACCOUNT"
echo "   If the new server is already live, restart it so it asks storage again:"
echo "   az containerapp revision restart -g $GROUP -n kingofwees --revision \$(az containerapp show -g $GROUP -n kingofwees --query properties.latestRevisionName -o tsv)"
