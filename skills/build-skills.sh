#!/usr/bin/env bash
set -euo pipefail

skills_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
dist_dir="$skills_dir/dist"
temporary_dir="$(mktemp -d)"
trap 'rm -rf -- "$temporary_dir"' EXIT

for tool in zip unzip; do
    if ! command -v "$tool" >/dev/null 2>&1; then
        echo "Missing required command: $tool" >&2
        exit 1
    fi
done

mkdir -p "$temporary_dir/archives"

common_dir="$skills_dir/common"
common_skill="$common_dir/SKILL.md"

if [[ ! -f "$common_skill" ]]; then
    echo "Missing common skill entrypoint: $common_skill" >&2
    exit 1
fi

clients=(chatgpt-web codex claude-web claude-code hermes opencode)
for client in "${clients[@]}"; do
    source_dir="$skills_dir/clients/$client"
    package_root="$temporary_dir/$client"
    package_dir="$package_root/project-memory"
    archive="ProjectMemory-skill-$client.zip"

    if [[ ! -d "$source_dir" ]]; then
        echo "Missing client source: $source_dir" >&2
        exit 1
    fi

    mkdir -p "$package_dir"
    cp -R "$common_dir/references" "$package_dir/references"
    cp "$common_skill" "$package_dir/SKILL.md"

    # Client-specific fields extend the shared YAML frontmatter, not its body.
    if [[ -f "$source_dir/frontmatter.yaml" ]]; then
        awk -v extra="$source_dir/frontmatter.yaml" '
            NR == 1 && $0 != "---" { exit 1 }
            $0 == "---" && ++delimiters == 2 {
                while ((status = getline line < extra) > 0) print line
                if (status < 0) exit 1
                close(extra)
            }
            { print }
            END { if (delimiters < 2) exit 1 }
        ' "$common_skill" > "$package_dir/SKILL.md"
    fi

    mkdir -p "$package_dir/instructions"
    case "$client" in
        chatgpt-web|claude-web)
            cp "$common_dir/instructions/web/"*.md "$package_dir/instructions/"
            ;;
        codex|opencode)
            cp "$common_dir/instructions/repository/INSTRUCTIONS.md" "$package_dir/instructions/AGENTS.md"
            ;;
        claude-code)
            cp "$common_dir/instructions/repository/INSTRUCTIONS.md" "$package_dir/instructions/CLAUDE.md"
            ;;
        hermes)
            cp "$common_dir/instructions/repository/INSTRUCTIONS.md" "$package_dir/instructions/SOUL.md"
            ;;
    esac

    if [[ -d "$source_dir/agents" ]]; then
        cp -R "$source_dir/agents" "$package_dir/agents"
        mkdir -p "$package_dir/assets"
        cp "$common_dir/assets/icon.svg" "$package_dir/assets/icon.svg"
    fi

    if grep -Fq '../../common/' "$package_dir/SKILL.md"; then
        echo "Unresolved repository-relative reference in $client/SKILL.md" >&2
        exit 1
    fi

    while IFS= read -r reference; do
        if [[ ! -f "$package_dir/$reference" ]]; then
            echo "Missing packaged reference for $client: $reference" >&2
            exit 1
        fi
    done < <(grep -oE 'references/[a-z0-9-]+\.md' "$package_dir/SKILL.md" | sort -u)

    (cd "$package_root" && zip -q -r "$temporary_dir/archives/$archive" project-memory)
    unzip -tqq "$temporary_dir/archives/$archive"
done

mkdir -p "$dist_dir"
for client in "${clients[@]}"; do
    archive="ProjectMemory-skill-$client.zip"
    mv -f "$temporary_dir/archives/$archive" "$dist_dir/$archive"
    echo "Created skills/dist/$archive"
done
