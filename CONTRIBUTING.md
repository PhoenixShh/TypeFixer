# Contributing to TypeFixer

Thanks for your interest in improving TypeFixer. This is a small, focused Windows desktop project, so clear and minimal changes are appreciated.

## Before you start

- Search existing issues and pull requests first.
- For security vulnerabilities, **do not open a public issue**. Use [GitHub Security Advisories](https://github.com/PhoenixShh/TypeFixer/security/advisories/new) and read [SECURITY.md](SECURITY.md).
- For larger features or behavior changes, open an issue to agree on the approach before writing a lot of code.

## Development

Requirements: Windows 10 (19041+) or Windows 11 x64, .NET 10 SDK, and Node.js 20+ for the Firebase function tests.

```powershell
dotnet build TypeFlow.slnx -c Release
dotnet test tests/TypeFlow.Tests/TypeFlow.Tests.csproj -c Release
node --check firebase/functions/index.js
node --test firebase/functions/appcheck.test.js
```

- Keep changes scoped to the request. Avoid unrelated refactors and formatting churn.
- Preserve the existing architecture and internal `TypeFlow.*` namespaces unless a change is explicitly about renaming them.
- UI changes should work in both English (LTR) and Persian (RTL), in both Amber Night and Paper & Ink themes, and at the font-scale extremes.
- Add or update tests for behavior changes. Do not weaken or skip a failing test to get a green build.
- Never commit secrets, API keys, tokens, private signing keys, local Firebase configuration, `.gh-token*`, `bin/`, `obj/`, `dist/`, or `work/`.

## Pull requests

- Use a clear title and describe what changed and why.
- Include the commands you ran and their results.
- Include screenshots for visible UI changes when possible.
- Keep pull requests focused; one logical change per PR is easiest to review.

## License

By contributing, you agree that your contributions are licensed under the MIT License in [LICENSE](LICENSE).
