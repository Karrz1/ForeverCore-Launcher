#!/usr/bin/env bash
# Prints the highest GLIBC_x.y symbol version every ELF file of a folder needs, and fails when one is newer than the limit.
#   check-glibc.sh <folder> [max-version]      (default 2.35: Ubuntu 22.04)
set -euo pipefail
dir=${1:?usage: check-glibc.sh <folder> [max-version]}
max=${2:-2.35}
worst=0
while IFS= read -r -d '' f; do
    head -c 4 "$f" 2>/dev/null | grep -q $'^\x7fELF' || continue
    need=$(objdump -T "$f" 2>/dev/null | grep -o 'GLIBC_[0-9][0-9.]*' | sed 's/^GLIBC_//' | sort -Vu | tail -n 1 || true)
    [[ -n "$need" ]] || continue
    if [[ "$(printf '%s\n%s\n' "$need" "$max" | sort -V | tail -n 1)" != "$max" ]]; then
        echo "TOO NEW: $f needs GLIBC_$need (limit $max)" >&2
        worst=1
    fi
done < <(find "$dir" -type f -print0)
if (( worst )); then exit 1; fi
echo "glibc check ok: nothing in $dir needs more than GLIBC_$max"
