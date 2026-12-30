## Summary

<!-- What changed and why? Keep it focused. -->

## Verification

- [ ] `dotnet build TypeFlow.slnx -c Release`
- [ ] `dotnet test tests/TypeFlow.Tests/TypeFlow.Tests.csproj -c Release`
- [ ] `node --check firebase/functions/index.js` and `node --test firebase/functions/appcheck.test.js` (if the Firebase function changed)
- [ ] Tested the affected UI in English and Persian, with both themes when relevant

## Checklist

- [ ] No secrets, tokens, API keys, private keys, or personal data are included.
- [ ] Existing behavior and appearance are preserved outside the intended change.
- [ ] Tests were added or updated for behavior changes.
- [ ] Documentation and screenshots were updated when needed.
- [ ] I agree to license this contribution under the MIT License.
