export interface User {
  id: number;
  email: string;
  nom: string;
  prenom: string;
  authProvider: string;
  isEmailVerified: boolean;
}

export interface AuthResponse {
  accessToken: string;
  user: User;
  expiresAt: string;
}

export interface LoginRequest {
  email: string;
  password: string;
}

export interface RegisterRequest {
  email: string;
  password: string;
  nom: string;
  prenom: string;
  termsAccepted: boolean;
}

export interface MicrosoftLoginRequest {
  idToken: string;
}
