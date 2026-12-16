import React from "react";
import { ArrowLeft, HeartPulse } from "lucide-react";
import { Link } from "react-router-dom";
import SubscriptionPlans from "./SubscriptionPlans";
import { getAdminSubscriptionAccount } from "../utils/subscriptionFlow";
import "./LandingPage.css";
export default function PlansPage(){
 const account = getAdminSubscriptionAccount();
 return <main className="subscription-page"><header className="subscription-page-nav"><Link to="/" className="subscription-page-brand"><HeartPulse size={24}/><span><b>CMS</b><small>Clinical Intelligence System</small></span></Link><Link to={account ? "/subscription" : "/"} className="subscription-back"><ArrowLeft size={16}/> {account ? "My subscription" : "Back to home"}</Link></header>{account && <section className="landing-account-notice" aria-label="Signed-in Admin"><strong>Welcome, {account.name || account.email}</strong><p>Choose your subscription below. Your registered account details will be used automatically.</p></section>}<SubscriptionPlans/></main>
}
