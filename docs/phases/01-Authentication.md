# Authentication

The SCG software is for instutions that are trying to structure their process and as such the login is for those institutions member. That means the users are registered by an administrator or already existed through the institution LDAP (industry standard). So that what we're gonna take into consideration, the user will log in with his email and password and in the auth slice, we're gonna have:

1) Login in the users database that the institution admin will populate (though an interface, and the user will have to change his password according to the company policy)
2) Login with the institution LDAP
3) Login with the entreprise SSO

When the application is first installed, we must provide the username and the password of the first administrator for the system that will have the permissions to create other users.

## Login page

The login page just gives some information about the system and has a form that accept the email and the password.

## Admin page to register client

If a user is an administrator for the entreprise, he'll have a page to add a new user

## Entreprise hierarchies

The entreprises can have complex hierarchies and when someone write a document he may need validation from his superior or even multiple validations. So the user management system must take this hierarchies into account as to handle the validations gracefully

## Login Flow

In the scope of this application, we'll support 3 flows as mentionned above: username and password directly in the local database, LDAP and the institution single sign on (SSO). So the flow will go as follow:

- The user enters username and password and submit the form
- In the backend, we go to the database with better auth and drizzle orm and search for this username
- If the username is not found, a not found error is issued
- If the username is found, we verify the authentication flow that is applied to this user
- We authenticate the user using the appropriate flow
- If the authentication succeed, we let the user in by managing the session using better auth
- If the authentication failed, the appropriate error is issued
