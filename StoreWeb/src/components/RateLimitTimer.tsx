import { useState, useEffect } from 'react';

interface RateLimitTimerProps {
    initialSeconds: number;
    onComplete?: () => void;
    className?: string;
    label?: string;
}

export const RateLimitTimer = ({ initialSeconds, onComplete, className = "", label = "Try again in" }: RateLimitTimerProps) => {
    const [timeLeft, setTimeLeft] = useState(initialSeconds);

    useEffect(() => {
        if (timeLeft <= 0) {
            onComplete?.();
            return;
        }

        const interval = setInterval(() => {
            setTimeLeft((prev) => prev - 1);
        }, 1000);

        return () => clearInterval(interval);
    }, [timeLeft, onComplete]);

    // Format MM:SS if > 60s, otherwise just SS
    const formatTime = (seconds: number) => {
        if (seconds <= 0) return "now";
        if (seconds < 60) return `${seconds}s`;
        const m = Math.floor(seconds / 60);
        const s = seconds % 60;
        return `${m}m ${s.toString().padStart(2, '0')}s`;
    };

    return (
        <span className={`font-mono font-medium ${className}`}>
            {label} {formatTime(timeLeft)}
        </span>
    );
};
