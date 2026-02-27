# Contributing to BizEnergy Driver SDK

Thank you for your interest in contributing! This guide will help you get started.

## Getting Started

1. Fork the repository
2. Clone your fork: `git clone https://github.com/YOUR_USERNAME/bizenergy-drivers.git`
3. Create a feature branch: `git checkout -b feature/my-driver`
4. Install git hooks: `bash scripts/setup-hooks.sh`

## Development Setup

### Prerequisites

- .NET 9 SDK or later
- Git

### Build & Test

```bash
dotnet build
dotnet test
```

### Pre-commit Hooks

Run `bash scripts/setup-hooks.sh` to install the sanitization pre-commit hook. This prevents accidental commits of secrets, credentials, or proprietary content.

## Contribution Guidelines

### Code Style

- Follow existing code conventions in the SDK
- Use `nullable` and `implicit usings` (already enabled in the project)
- Add XML documentation comments to all public APIs
- Use `record` types for immutable data transfer objects

### Pull Request Process

1. Ensure your code builds without warnings: `dotnet build`
2. Ensure all tests pass: `dotnet test`
3. Ensure the sanitization check passes: `bash scripts/sanitize-check.sh`
4. Update documentation if you changed public APIs
5. Write a clear PR description explaining the change

### What We Accept

- New example drivers (great way to contribute!)
- Bug fixes in the SDK
- Documentation improvements
- Test coverage improvements
- Performance optimizations

### What We Don't Accept

- Changes that add proprietary protocol implementations
- Code containing hardcoded credentials or secrets
- Changes that break backward compatibility without discussion
- Dependencies on proprietary or non-OSS packages

## Creating a New Example Driver

1. Copy `examples/SkeletonDriver/` as a starting point
2. Implement the abstract methods from `DriverBase`
3. Add a `README.md` with setup instructions
4. Add a `Dockerfile` for containerized deployment
5. Ensure all configuration uses environment variables (no hardcoded values)

## Reporting Issues

- Use GitHub Issues for bug reports and feature requests
- Include steps to reproduce for bugs
- Include your .NET version and OS

## Security

If you discover a security vulnerability, please report it responsibly. See [SECURITY.md](SECURITY.md).

## License

By contributing, you agree that your contributions will be licensed under the Apache License 2.0.
