using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Threading;

namespace Assets_Editor
{
    public class ShowList : INotifyPropertyChanged
    {
        private uint id;
        private uint cid;
        private String name;

        private List<ImageSource> images;
        private ImageSource image;
        private DispatcherTimer animationTimer;
        private int currentFrameIndex;
        private const double frameInterval = 100;
        private bool exported;
        public uint Id
        {
            get => id;
            set
            {
                if (id != value)
                {
                    id = value;
                    NotifyPropertyChanged(nameof(Id));
                }
            }
        }
        public uint Cid
        {
            get => cid;
            set
            {
                if (cid != value)
                {
                    cid = value;
                    NotifyPropertyChanged(nameof(Cid));
                }
            }
        }
        public List<ImageSource> Images
        {
            get => images;
            set
            {
                if (images != value)
                {
                    images = value;
                    NotifyPropertyChanged(nameof(Images));
                    ResetAnimation();
                }
            }
        }
        public ImageSource Image
        {
            get => image;
            set
            {
                if (image != value)
                {
                    image = value;
                    NotifyPropertyChanged(nameof(Image));
                }
            }
        }
        public bool Exported
        {
            get => exported;
            set
            {
                if (exported != value)
                {
                    exported = value;
                    NotifyPropertyChanged(nameof(Exported));
                }
            }
        }
        public String Name
        {
            get => name;
            set
            {
                if (name != value)
                {
                    name = value;
                    NotifyPropertyChanged(nameof(Name));
                }
            }
        }
        public event PropertyChangedEventHandler PropertyChanged;

        public ShowList()
        {
            images = new List<ImageSource>();
        }

        private void OnAnimationTick(object sender, EventArgs e)
        {
            currentFrameIndex = (currentFrameIndex + 1) % Images.Count;
            Image = Images[currentFrameIndex];
        }

        public void StartAnimation()
        {
            animationTimer?.Stop();
            if (Images == null || Images.Count == 0)
                return;

            currentFrameIndex = 0;
            Image = Images[0];
            if (Images.Count > 1)
            {
                animationTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(frameInterval),
                    DispatcherPriority.Background, OnAnimationTick, Dispatcher.CurrentDispatcher);
                animationTimer.Start();
            }
        }

        public void StopAnimation()
        {
            animationTimer?.Stop();
            currentFrameIndex = 0;
            if (Images != null && Images.Count > 0)
                Image = Images[0];
        }

        internal void ClearThumbnail(ImageSource? firstFrame = null)
        {
            animationTimer?.Stop();
            Images?.Clear();
            Image = firstFrame;
        }

        private void ResetAnimation()
        {
            StopAnimation();
            StartAnimation();
        }

        protected void NotifyPropertyChanged(string propName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
        }
    }
}
