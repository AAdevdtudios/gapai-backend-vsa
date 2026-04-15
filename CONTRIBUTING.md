# Contributing

Thanks for your interest in contributing.

## Ground Rules

- Do not commit secrets. Never add `.env` files, API keys, or credentials.
- Keep changes focused and easy to review.
- Prefer small PRs with clear commit messages.
- Add/update docs when behavior changes.

## Local Development

1. Copy `Core/.env.example` to `Core/.env` and fill in local values.
2. Run Postgres + Redis (docker-compose is fine).
3. Run the backend from `Core.sln`.

## Pull Requests

- Explain the "why" in the PR description.
- Include test notes (what you ran, what you clicked).
- If you add a new endpoint, update `Core/README.md` where appropriate.

