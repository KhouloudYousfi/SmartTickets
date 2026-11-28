import { axiosClient } from './axiosClient';
import { AuthResponse, LoginRequest, MicrosoftLoginRequest } from '../types/auth';

export const authApi = {
  login: (data: LoginRequest) =>
    axiosClient.post<AuthResponse>('/auth/login', data),

  microsoftLogin: (data: MicrosoftLoginRequest) =>
    axiosClient.post<AuthResponse>('/auth/microsoft/login', data),

  refresh: () =>
    axiosClient.post<AuthResponse>('/auth/refresh'),

  logout: () =>
    axiosClient.post('/auth/logout'),

  me: () =>
    axiosClient.get('/auth/me'),

  linkMicrosoft: (idToken: string, currentPassword: string) =>
    axiosClient.post<AuthResponse>('/auth/link-microsoft', { idToken, currentPassword }),
};
