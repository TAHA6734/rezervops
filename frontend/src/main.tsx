import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { createBrowserRouter, RouterProvider } from 'react-router'
import './index.css'
import Layout from './components/Layout'
import { ErrorPage, NotFound } from './components/ErrorPage'
import Home from './pages/Home'
import HotelDetail from './pages/HotelDetail'
import ReservationForm from './pages/ReservationForm'
import Confirmation from './pages/Confirmation'
import MyReservations from './pages/MyReservations'

const router = createBrowserRouter([
  {
    path: '/',
    element: <Layout />,
    errorElement: <ErrorPage />,
    children: [
      { index: true, element: <Home /> },
      { path: 'oteller/:id', element: <HotelDetail /> },
      { path: 'rezervasyon', element: <ReservationForm /> },
      { path: 'rezervasyon/:id', element: <Confirmation /> },
      { path: 'rezervasyonlarim', element: <MyReservations /> },
      { path: '*', element: <NotFound /> },
    ],
  },
])

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <RouterProvider router={router} />
  </StrictMode>,
)
