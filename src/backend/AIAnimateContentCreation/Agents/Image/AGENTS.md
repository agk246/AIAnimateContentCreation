# Image Agent Rules

- Controllers and workflows should depend on `IImageAgent`.
- Keep provider-specific HTTP logic in `Providers/*`.
- Keep request/provider contracts in `Contracts/*`.
