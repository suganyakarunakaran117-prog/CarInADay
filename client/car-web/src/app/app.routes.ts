import { Routes } from '@angular/router';
import { carUserGuard } from './core/auth/guards';

export const routes: Routes = [
  { path: 'login', loadComponent: () => import('./features/auth/login').then((m) => m.LoginPage), title: 'Sign in · CAR' },
  { path: 'unauthorized', loadComponent: () => import('./features/auth/unauthorized').then((m) => m.UnauthorizedPage), title: 'No access · CAR' },
  {
    path: '',
    canActivate: [carUserGuard],
    children: [
      { path: 'dashboard', loadComponent: () => import('./features/dashboard/dashboard').then((m) => m.DashboardPage), title: 'Dashboard · CAR' },
      { path: 'cars', loadComponent: () => import('./features/cars/car-list').then((m) => m.CarListPage), title: 'CARs · CAR' },
      { path: 'cars/new', loadComponent: () => import('./features/cars/car-create').then((m) => m.CarCreatePage), title: 'Raise a CAR · CAR' },
      { path: 'cars/:id', loadComponent: () => import('./features/cars/car-detail').then((m) => m.CarDetailPage), title: 'CAR detail · CAR' },
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
    ],
  },
  { path: '**', redirectTo: 'dashboard' },
];
