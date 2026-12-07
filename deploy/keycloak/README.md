# Keycloak realm imports

The AppHost mounts this folder into the Keycloak container (`/opt/keycloak/data/import`), and Keycloak imports every `<realm>-realm.json` file in it
when that realm doesn't exist yet. Phase 0 task D1 adds `sgc-dev-realm.json`, the development realm.

Keycloak keeps its data in the `sgc-keycloak-data` volume, so a changed realm file is imported only after that volume is deleted.
