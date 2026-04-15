# GapAI

GapAI is an AI-powered study platform that helps students learn from their own materials instead of relying on generic chat alone.

## What It Does

- Upload notes, PDFs, and links into a personal study library
- Organize study materials into projects
- Generate adaptive questions and evaluate answers
- Chat with AI using project/library context
- Track learning progress and activity
- Generate research/report notes from grounded sources
- Support subscriptions, analytics, feedback, and support workflows

## Tech Stack

- `.NET 9`
- `FastEndpoints`
- `PostgreSQL`
- `Redis`
- `Ollama / Gemini / OpenAI-ready AI routing`
- `Stripe` for billing

## Repo Layout

- `Core/` contains the backend application
- `Core/README.md` contains the backend architecture map
- `Core/.env.example` shows the environment variables required to run the project

## Local Setup

1. Copy `Core/.env.example` to `Core/.env`
2. Set your local values for database, JWT, AI provider, and optional Stripe keys
3. Run PostgreSQL and Redis
4. Start the backend with the `Core.sln` solution

## Seeding

- Demo/admin seeding is not automatic
- Local seed flows are explicit opt-in through `SEED_ADMIN_ENABLED=true` and `SEED_COMING_SOON_ENABLED=true`
- Admin seeding also requires `SEED_ADMIN_PASSWORD` to be set
- Keep both seed flags `false` for any public or production deployment

## Notes

- Local uploads are ignored from Git
- Private docs and local environment files are not tracked
- This repo is being prepared as a public portfolio project, so some internal product work may still be in progress
