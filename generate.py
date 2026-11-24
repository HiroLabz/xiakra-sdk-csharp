"""Generate the .NET SDK with pinned OpenAPI Generator; no API server required."""

from __future__ import annotations

import argparse
import copy
import hashlib
import json
import shutil
import subprocess
import tempfile
import urllib.request
import uuid
from pathlib import Path

ROOT = Path(__file__).resolve().parent
VERSION = "7.25.0"
SHA256 = "41ce4f6b07f196676439d710759fa1ced7a08066d06ff1bf314681470289efae"


def prepare(spec: dict) -> dict:
    """Prune unreachable models and simplify a JSON Schema tautology for codegen."""
    spec = copy.deepcopy(spec)
    schemas = spec["components"]["schemas"]
    used: set[str] = set()

    def visit(value: object) -> None:
        if isinstance(value, dict):
            ref = value.get("$ref", "")
            if ref.startswith("#/components/schemas/"):
                name = ref.rsplit("/", 1)[1]
                if name not in used:
                    used.add(name)
                    visit(schemas[name])
            for child in value.values():
                visit(child)
        elif isinstance(value, list):
            for child in value:
                visit(child)

    visit(spec["paths"])
    spec["components"]["schemas"] = {k: v for k, v in schemas.items() if k in used}

    def simplify(value: object) -> None:
        if isinstance(value, dict):
            # anyOf containing {} accepts every JSON value, including null. The
            # generator otherwise emits a reference to a nonexistent AnyOf type.
            if {} in value.get("anyOf", []):
                del value["anyOf"]
            for child in value.values():
                simplify(child)
        elif isinstance(value, list):
            for child in value:
                simplify(child)

    simplify(spec)
    return spec


def patch_body_models(spec: dict) -> set[str]:
    """The models sent as a PATCH body: a partial update, where an unset field means keep."""
    names: set[str] = set()
    for item in spec["paths"].values():
        body = item.get("patch", {}).get("requestBody", {})
        for media in body.get("content", {}).values():
            ref = media.get("schema", {}).get("$ref", "")
            if ref.startswith("#/components/schemas/"):
                names.add(ref.rsplit("/", 1)[1])
    return names


EMIT_ALWAYS = ("EmitDefaultValue = true", "EmitDefaultValue = false")


def omit_unset_fields(models: Path, names: set[str]) -> None:
    """Leave a PATCH body's unset (null) fields out of its JSON.

    The generator marks every member ``EmitDefaultValue = true``, so a PATCH that sets one
    field also sends ``null`` for every other one, and the server clears them. With ``false``,
    Newtonsoft writes only the members the caller set. A required member keeps ``true``, so a
    required ``0`` or ``false`` is still sent.
    """
    for name in sorted(names):
        path = models / f"{name}.cs"
        text = path.read_text(encoding="utf-8")
        if "EmitDefaultValue = true" not in text and "EmitDefaultValue = false" not in text:
            raise SystemExit(f"Generated {name} changed shape; update generate.py")
        lines = [
            line if "IsRequired = true" in line else line.replace(*EMIT_ALWAYS)
            for line in text.splitlines(keepends=True)
        ]
        path.write_text("".join(lines), encoding="utf-8")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--jar", type=Path)
    args = parser.parse_args()
    jar = args.jar or ROOT / ".generator-cache" / f"openapi-generator-cli-{VERSION}.jar"
    if not jar.exists():
        jar.parent.mkdir(parents=True, exist_ok=True)
        urllib.request.urlretrieve(  # noqa: S310 -- fixed HTTPS Maven Central URL
            "https://repo.maven.apache.org/maven2/org/openapitools/"
            f"openapi-generator-cli/{VERSION}/openapi-generator-cli-{VERSION}.jar",
            jar,
        )
    if hashlib.sha256(jar.read_bytes()).hexdigest() != SHA256:
        raise SystemExit("Generator checksum does not match the pinned release")
    java = shutil.which("java")
    if not java:
        raise SystemExit("Java 11+ is required to run OpenAPI Generator")
    actual = subprocess.check_output(  # noqa: S603 -- pinned JAR, no shell
        [java, "-jar", str(jar), "version"], text=True
    ).strip()
    if actual != VERSION:
        raise SystemExit(f"Expected OpenAPI Generator {VERSION}, got {actual}")
    with tempfile.TemporaryDirectory(prefix="hiro-csharp-") as temp:
        temporary = Path(temp)
        input_path = temporary / "openapi.json"
        spec = json.loads((ROOT / "openapi.json").read_text(encoding="utf-8"))
        input_path.write_text(json.dumps(prepare(spec)), encoding="utf-8")
        output = temporary / "generated"
        subprocess.run(  # noqa: S603 -- pinned JAR, local paths, no shell
            [
                java,
                "-jar",
                str(jar),
                "generate",
                "-i",
                str(input_path),
                "-g",
                "csharp",
                "--library",
                "httpclient",
                "-o",
                str(output),
                "-c",
                str(ROOT / "generator.json"),
                "--global-property",
                "apiTests=false,modelTests=false,apiDocs=false,modelDocs=false",
            ],
            check=True,
        )
        source = output / "src" / "HiroAi"
        project = source / "HiroAi.csproj"
        text = project.read_text(encoding="utf-8")
        # System.Web is a .NET Framework reference emitted by the template;
        # netstandard2.1 already supplies the HttpUtility API through its facade.
        text = text.replace('    <Reference Include="System.Web" />', "")
        project.write_text(text, encoding="utf-8")
        # The generated ApiException is not partial; ApiException.Hiro.cs (hand-written) adds
        # the API's string error code to it, so the class must be.
        exception = source / "Client" / "ApiException.cs"
        text = exception.read_text(encoding="utf-8")
        declaration = "public class ApiException : Exception"
        if declaration not in text:
            raise SystemExit("Generated ApiException changed shape; update generate.py")
        exception.write_text(
            text.replace(declaration, "public partial class ApiException : Exception"),
            encoding="utf-8",
        )
        omit_unset_fields(source / "Model", patch_body_models(spec))
        destination = ROOT / "src" / "HiroAi"
        # Delete only files previously generated by this script, not extensions.
        manifest = ROOT / "generated-files.json"
        previous = json.loads(manifest.read_text()) if manifest.exists() else []
        current = sorted(p.relative_to(source).as_posix() for p in source.rglob("*") if p.is_file())
        for name in set(previous) - set(current):
            target = (destination / name).resolve()
            if not target.is_relative_to(destination.resolve()):
                raise ValueError(f"Unsafe generated path: {name}")
            target.unlink(missing_ok=True)
        shutil.copytree(source, destination, dirs_exist_ok=True)
        manifest.write_text(json.dumps(current, indent=2) + "\n", encoding="utf-8")
        mirror_unity_package(destination)
    print(f"Generated {len(current)} files with OpenAPI Generator {VERSION}")


UNITY_MIRRORED_FOLDERS = ("Api", "Model", "Client", "Streaming")


def mirror_unity_package(destination: Path) -> None:
    """Keep unity/Runtime/Generated a straight copy of the Api/Model/Client folders.

    Not the whole src/HiroAi tree: HiroAi.csproj and any future project-root files
    are .NET build plumbing Unity's asmdef-based compilation never reads. Deletes
    stale mirrored files the same way the main copy above does, so a model removed
    upstream does not linger in the Unity package either.
    """
    mirror_root = ROOT / "unity" / "Runtime" / "Generated"
    for folder in UNITY_MIRRORED_FOLDERS:
        source_folder = destination / folder
        mirror_folder = mirror_root / folder
        current_files = {p.relative_to(source_folder).as_posix() for p in source_folder.rglob("*.cs") if p.is_file()}
        if mirror_folder.exists():
            # Only .cs files are ever mirrored from source_folder, so only .cs files
            # can be stale generator output. .meta files (and anything else Unity
            # keeps alongside them) have no counterpart in source_folder and must
            # never be diffed against current_files, or every .meta file looks
            # "removed upstream" and gets deleted -- and regenerated with a fresh,
            # unstable GUID -- on every run.
            existing_files = {p.relative_to(mirror_folder).as_posix() for p in mirror_folder.rglob("*.cs") if p.is_file()}
            for name in existing_files - current_files:
                (mirror_folder / name).unlink(missing_ok=True)
                meta = (mirror_folder / name).with_suffix((mirror_folder / name).suffix + ".meta")
                meta.unlink(missing_ok=True)
        shutil.copytree(source_folder, mirror_folder, dirs_exist_ok=True)
    write_missing_unity_metas(mirror_root)


SCRIPT_META = """fileFormatVersion: 2
guid: {guid}
MonoImporter:
  externalObjects: {{}}
  serializedVersion: 2
  defaultReferences: []
  executionOrder: 0
  icon: {{instanceID: 0}}
  userData:
  assetBundleName:
  assetBundleVariant:
"""

FOLDER_META = """fileFormatVersion: 2
guid: {guid}
folderAsset: yes
DefaultImporter:
  externalObjects: {{}}
  userData:
  assetBundleName:
  assetBundleVariant:
"""


def write_missing_unity_metas(mirror_root: Path) -> None:
    """Give every mirrored file and folder a .meta, keeping the GUIDs of existing ones.

    A UPM git package is read-only, so Unity silently ignores an asset without a .meta there
    instead of creating one. Only missing files are written, so committed GUIDs stay stable.
    """
    for path in sorted(mirror_root.rglob("*")):
        if path.suffix == ".meta":
            continue
        meta = path.with_name(path.name + ".meta")
        if meta.exists():
            continue
        if path.is_dir():
            template = FOLDER_META
        elif path.suffix == ".cs":
            template = SCRIPT_META
        else:
            continue
        meta.write_text(template.format(guid=uuid.uuid4().hex), encoding="utf-8")


if __name__ == "__main__":
    main()
