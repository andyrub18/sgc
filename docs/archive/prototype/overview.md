# Project overview

SGC (French for Système de Gestion de Connaissance) is a procduct that centralize all the knowledge of an Entreprise in a structured way. The problem it solves is as follows: When an employee is not in the entreprise anymore, they go with a lot of knowledge that is important to the entreprise and the training of the new employee is costly both in time and money. So SGC is aiming to solve this problem by offering an easy way to document the procedures, the workflows and the entreprise knowledge in a structured and secured way.

## Problems tackled

- Knowledge loss with employee quitting
- Lack or misdocumentation of procedures
- Non stadardized procedures which cause errors and ineffiency
- Integration of new employee that becomes costly
- Lack of trackability and audit trail about decisions and modifications

## Objectives

The main objectives of this project is to document the procedures and workflow of the Entreprise so people can retrieve and search them in a user friendly way. The system should have those functionalities:

- Text editor to create differents types of documents (guides, SOP (Standard Operation Procedures), forms etc...)
- Document uploading (docx, pdf)
- Document tree
- Document management
- Flexible authentication management to match the entreprises hierarchical tree
- Versioning and history
- Workflow for document validation
- Workflow guidance
- Audit trail
- Advanced search

## Scope

This project will have 2 variants:

1) On premise for entreprises who'll want to keep their data in their infrastructure
2) As a SaaS product who'll be hosted on the cloud with multitenancy for multiple entreprise

This project will support internationalization (i18n) and will begin with 3 languages:

- French (The default)
- Haitian Creole
- English

The site per se will provide those 3 languages in the UI strings via Translation files and the Locale-aware formatting with the Intl API. The routing strategy will be done via path-prefix: /fr/workflows/onboaring/..., /ht/workflows/onboarding/ and /en/workflows/onboarding

## What we'll use

- This project is a web project so we'll use TypeScript (obviously) with React and Tanstack Start.
- For the text editor, we'll use TipTap
- For the authentication layer, we'll use better auth with social media login
- For the workflow, we'll use @xyflow/react
- For the database we'll use drizzle orm with PostgreSQL
- For the Intl API, we'll use react-i18next
- For the search, we'll use Meilisearch
- For email sending, we'll use Resend (SaaS) / configurable SMTP (self-hosted)
