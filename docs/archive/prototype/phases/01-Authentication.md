# Authentication

The SCG software is for instutions that are trying to structure their process and as such the login is for those institutions member. That means the users are registered by an administrator or already existed through the institution LDAP (industry standard). So that what we're gonna take into consideration, the user will log in with his email and password and in the auth slice, we're gonna have:

1) Login in the users database that the institution admin will populate (though an interface, and the user will have to change his password according to the company policy)
2) Login with the institution LDAP
3) Login with the entreprise SSO

When the application is first installed, we must provide the username and the password of the first administrator for the system that will have the permissions to create other users.

## Authorization

The SGC follows an role based access control (RBAC). Each role can have a set of permission:

- Create standard operation precedure (SOP) document
- Create SOP template
- Validate SOP document
- Create SOP associated document template
- Create SOP associated document
- Create other user
- Change user role
- Validate SOP document
etc...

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

## Login UI

The login markup will be something like that:

```tsx
import { useState } from "react";
import { CheckCircle, Shield, MapPin, Moon, Sun } from "lucide-react";
import { USERS_DATA } from "../constants/data";
import type { Lang } from "../types";

const LANGS = ["fr", "en", "ht"] as const;
const LANG_LABEL: Record<Lang, string> = { fr: "FR", en: "EN", ht: "HT" };

export default function Login({
 onLogin,
 dark,
 setDark,
 lang,
 setLang,
}: {
 onLogin: (user: (typeof USERS_DATA)[number]) => void;
 dark: boolean;
 setDark: (v: boolean) => void;
 lang: Lang;
 setLang: (v: Lang) => void;
}) {
 const [email, setEmail] = useState("");
 const [pass, setPass] = useState("");
 const [error, setError] = useState("");

 const langNext = LANGS[(LANGS.indexOf(lang) + 1) % LANGS.length];

 function handleSubmit() {
  const user = USERS_DATA.find(u => u.email === email.trim());
  if (!user) {
   setError("Email ou mot de passe incorrect.");
   return;
  }
  setError("");
  onLogin(user);
 }

 const borderColor = dark ? "#172033" : "#DDE3F0";
 const bg = dark ? "#0C1525" : "#FFF";
 const inputBg = dark ? "#111E33" : "#F4F7FD";
 const textColor = dark ? "#E0EAFF" : "#0F172A";
 const mutedColor = dark ? "#6B85AA" : "#5A6B8A";

 return (
  <div className="flex min-h-screen">
   {/* Left panel — hidden on mobile */}
   <div className="hidden sm:flex flex-1 flex-col justify-center items-center p-12 bg-linear-to-br from-[#0F2472] via-[#1D4ED8] to-[#6D28D9] relative overflow-hidden">
    <div
     className="absolute inset-0 opacity-[.07]"
     style={{
      backgroundImage: "radial-gradient(circle,#fff 1px,transparent 1px)",
      backgroundSize: "32px 32px",
     }}
    />
    <div className="relative max-w-100 text-center">
     <div className="w-18 h-18 rounded-[22px] mx-auto mb-6 bg-white/10 backdrop-blur-[10px] flex items-center justify-center border border-white/20">
      <span className="text-white text-3xl font-black">S</span>
     </div>
     <h1 className="text-white text-3xl font-black mb-2.5 tracking-tight">
      SGC
     </h1>
     <p className="text-white/70 text-sm leading-relaxed mb-12">
      Centralisez, structurez et protégez les procédures de votre
      organisation.
     </p>
     {[
      {
       icon: <CheckCircle size={15} />,
       text: "Procédures et politiques accessibles à toute votre équipe",
      },
      {
       icon: <Shield size={15} />,
       text: "Workflow d'approbation et traçabilité complète",
      },
      {
       icon: <MapPin size={15} />,
       text: "Conçu pour les organisations haïtiennes et caribéennes",
      },
     ].map(item => (
      <div
       key={item.text}
       className="flex items-center gap-2.5 text-left mb-3"
      >
       <span className="text-white/50 shrink-0">{item.icon}</span>
       <span className="text-white/80 text-sm">{item.text}</span>
      </div>
     ))}
    </div>
   </div>

   {/* Right panel */}
   <div
    style={{ background: bg }}
    className="flex-1 sm:flex-none sm:w-105 flex flex-col justify-center items-center p-8 sm:p-12 relative"
   >
    {/* Top controls */}
    <div className="absolute top-4 right-4 flex gap-1.5">
     <button
      onClick={() => setLang(langNext)}
      aria-label="Changer de langue"
      style={{ border: `1px solid ${borderColor}`, color: mutedColor }}
      className="h-7.5 px-2.5 rounded-lg bg-transparent cursor-pointer text-xs font-extrabold font-sans"
     >
      {LANG_LABEL[lang]}
     </button>
     <button
      onClick={() => setDark(!dark)}
      aria-label={dark ? "Mode clair" : "Mode sombre"}
      style={{ border: `1px solid ${borderColor}` }}
      className="w-7.5 h-7.5 rounded-lg bg-transparent cursor-pointer flex items-center justify-center"
     >
      {dark ? (
       <Sun size={13} color="#FBBF24" />
      ) : (
       <Moon size={13} color="#5A6B8A" />
      )}
     </button>
    </div>

    <div style={{ width: "100%", maxWidth: 310 }}>
     <h2
      style={{ color: textColor }}
      className="text-[22px] font-black mb-1 tracking-tight"
     >
      Connexion
     </h2>
     <p style={{ color: mutedColor }} className="text-sm mb-6">
      Accédez à votre espace de connaissances
     </p>

     <div className="flex flex-col gap-3.5">
      <div>
       <label
        htmlFor="login-email"
        style={{ color: mutedColor }}
        className="text-xs font-extrabold block mb-1.5 tracking-wider"
       >
        ADRESSE EMAIL
       </label>
       <input
        id="login-email"
        value={email}
        onChange={e => setEmail(e.target.value)}
        placeholder="mc.dupont@konbitek.ht"
        style={{
         border: `1px solid ${borderColor}`,
         background: inputBg,
         color: textColor,
        }}
        className="w-full p-2.5 rounded-[9px] text-sm outline-none"
       />
      </div>

      <div>
       <div className="flex justify-between mb-1.5">
        <label
         htmlFor="login-pass"
         style={{ color: mutedColor }}
         className="text-xs font-extrabold tracking-wider"
        >
         MOT DE PASSE
        </label>
        <button
         type="button"
         className="text-xs text-[#1D4ED8] cursor-pointer font-semibold bg-transparent border-none p-0"
         onClick={() =>
          alert(
           "Réinitialisation du mot de passe — contactez votre administrateur.",
          )
         }
        >
         Oublié ?
        </button>
       </div>
       <input
        id="login-pass"
        type="password"
        value={pass}
        onChange={e => setPass(e.target.value)}
        placeholder="••••••••"
        onKeyDown={e => e.key === "Enter" && handleSubmit()}
        style={{
         border: `1px solid ${borderColor}`,
         background: inputBg,
         color: textColor,
        }}
        className="w-full p-2.5 rounded-[9px] text-sm outline-none"
       />
      </div>

      {error && (
       <div className="text-[12px] text-red-text bg-red-light px-3 py-2 rounded-lg font-semibold">
        {error}
       </div>
      )}

      <button
       onClick={handleSubmit}
       className="w-full py-3 mt-1 rounded-[9px] bg-linear-to-br from-[#1D4ED8] to-[#7C3AED] text-white font-extrabold text-[13.5px] border-none cursor-pointer font-sans"
      >
       Se connecter →
      </button>

      <div
       style={{
        background: dark ? "#0F1E3A" : "#EFF6FF",
        color: dark ? "#364F6E" : "#94A3B8",
       }}
       className="text-center text-xs px-3 py-2 rounded-lg"
      >
       🔒 Démo — Connexion en tant qu'Admin Konbitek
      </div>
     </div>
    </div>
   </div>
  </div>
 );
}
```

To do the adaptation properly:

- We will use tanstack form to handle the login submission
- We'll have dark mode properly (See ../UI.md)
- We'll use react-i18next and Json files for i18n
